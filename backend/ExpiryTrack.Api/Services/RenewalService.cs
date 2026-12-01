using Microsoft.EntityFrameworkCore;
using ExpiryTrack.Api.Data;
using ExpiryTrack.Api.DTO;
using ExpiryTrack.Api.Models;
using ExpiryTrack.Api.Models.Enums;

namespace ExpiryTrack.Api.Services;

// the renewal workflow: submit, finance review, approve, reject, clarification and complete
// every step changes the request status, adds a RequestAction to the history and sends a notification
public class RenewalService
{
    private readonly AppDbContext _db;

    public RenewalService(AppDbContext db)
    {
        _db = db;
    }

    // the employee submits a renewal request for their item
    public async Task<RenewalResult> SubmitAsync(int itemId, int userId, SubmitRenewalRequest data)
    {
        // load the item with its current period, department and category
        Item? item = await _db.Items.Where(i => i.Id == itemId)
             .Include(i => i.CurrentPeriod)
             .Include(i => i.Department)
             .Include(i => i.Category)
             .FirstOrDefaultAsync();

        // only the responsible employee can submit a request for the item
        if (item == null || userId != item.ResponsibleUserId)
        {
            return new RenewalResult { NotFound = true };
        }

        // renewal is only possible when the item is expiring soon or already expired
        if (item.LifecycleState != LifecycleState.ExpiringSoon && item.LifecycleState != LifecycleState.Expired)
        {
            return new RenewalResult { Error = $"{item.Name} can only be renewed when it is expiring soon or expired." };
        }

        // only one open request per period
        bool openRequest = await _db.RenewalRequests
            .Where(r => r.PeriodId == item.CurrentPeriodId)
            .Where(r => r.Status != RequestStatus.Completed && r.Status != RequestStatus.Rejected)
            .AnyAsync();

        if (openRequest)
        {
            return new RenewalResult { Error = $"{item.Name} already has an open renewal request." };
        }

        // the new period starts the day after the current one ends,
        // so the proposed date must be at least one day after that
        if (data.ProposedExpirationDate <= item.CurrentPeriod!.ExpirationDate.AddDays(1))
        {
            return new RenewalResult { Error = "The proposed expiration date must be at least two days after the current expiration date." };
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (data.ProposedExpirationDate <= today)
        {
            return new RenewalResult { Error = "The proposed expiration date must be later than today." };
        }

        // department needs a manager
        if (item.Department.ManagerId == null)
        {
            return new RenewalResult { Error = "There is no department manager to forward the request to." };
        }

        if (item.Category.RequiresFinancialReview && data.ProposedCost == null)
        {
            return new RenewalResult { Error = "A proposed cost is required for renewals in this category." };
        }

        // finance reviews the request only if the category requires it
        // and the cost is at or above the threshold (no threshold means it is always reviewed)
        var needsReview = data.ProposedCost != null && item.Category.RequiresFinancialReview &&
                          (item.Category.FinanceReviewThreshold == null ||
                           data.ProposedCost >= item.Category.FinanceReviewThreshold);

        if (needsReview)
        {
            bool hasFinanceOfficer = await _db.Users
                .AnyAsync(u => u.Role.Name == "FinanceOfficer" && u.IsActive);

            if (!hasFinanceOfficer)
            {
                return new RenewalResult { Error = "There is no active finance officer to review this request." };
            }
        }

        DateTime now = DateTime.UtcNow;

        // the first status depends on whether finance needs to review it
        RenewalRequest request = new RenewalRequest
        {
            Status = needsReview ? RequestStatus.PendingFinancialReview : RequestStatus.PendingManagerApproval,
            NeedsFinancialReview = needsReview,
            ProposedExpirationDate = data.ProposedExpirationDate,
            ProposedCost = data.ProposedCost,
            Justification = data.Justification,
            PeriodId = item.CurrentPeriodId!.Value,
            RequestedByUserId = userId,
            SubmittedAt = now,
        };

        // the first record in the request history
        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.Submitted,
            FromStatus = null,
            ToStatus = needsReview ? RequestStatus.PendingFinancialReview : RequestStatus.PendingManagerApproval,
            ActorUserId = userId,
            CreatedAt = now,
        };
        // adding the action to request.Actions saves it together with the request
        request.Actions.Add(action);
        _db.RenewalRequests.Add(request);

        // notify the next person: all active finance officers or the manager directly
        if (needsReview)
        {
            List<User> financeOfficers = await _db.Users
                .Where(u => u.Role.Name == "FinanceOfficer")
                .Where(u => u.IsActive)
                .ToListAsync();

            foreach (var financeOfficer in financeOfficers)
            {
                Notification notification = new Notification()
                {
                    Type = "RequestSubmitted",
                    Message = $"A renewal request for {item.Name} was submitted and needs financial review.",
                    Request = request,
                    RecipientUserId = financeOfficer.Id,
                    CreatedAt = now,
                };
                _db.Notifications.Add(notification);
            }
        }
        else
        {
            Notification notification = new Notification
            {
                Type = "RequestSubmitted",
                Message = $"A renewal request for {item.Name} was submitted and needs your decision.",
                Request = request,
                RecipientUserId = item.Department.ManagerId.Value,
                CreatedAt = now,
            };
            _db.Notifications.Add(notification);
        }

        // one SaveChanges, so the request, the action and the notifications are saved together
        await _db.SaveChangesAsync();
        return new RenewalResult { Request = request };
    }

    // a finance officer gives a recommendation (Approve or Reject), it only advises the manager
    // after the review the request always goes to the manager
    public async Task<RenewalResult> FinanceReviewAsync(int requestId, int userId, FinanceReviewRequest data)
    {
        RenewalRequest? request = await _db.RenewalRequests
            .Include(r => r.Period)
            .ThenInclude(p => p.Item)
            .ThenInclude(i => i.Department)
            .SingleOrDefaultAsync(r => r.Id == requestId);

        // a request that doesn't need a review is treated as not found here
        if (request == null || !request.NeedsFinancialReview)
        {
            return new RenewalResult { NotFound = true };
        }

        // the request must still be waiting for the review
        if (request.Status != RequestStatus.PendingFinancialReview)
        {
            return new RenewalResult { Error = "This request has already been processed." };
        }

        request.Status = RequestStatus.PendingManagerApproval;
        DateTime now = DateTime.UtcNow;

        // save the recommendation and the comment in the request history
        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.FinanceReviewed,
            FromStatus = RequestStatus.PendingFinancialReview,
            ToStatus = RequestStatus.PendingManagerApproval,
            FinancialRecommendation = data.Recommendation,
            Comment = data.Comment,
            ActorUserId = userId,
            CreatedAt = now,
        };

        request.Actions.Add(action);

        // notify the manager that the request is ready for a decision
        if (request.Period.Item.Department.ManagerId != null)
        {
            Notification notification = new Notification()
            {
                Type = "RequestReviewed",
                Message = $"{request.Period.Item.Name} has been reviewed by finance and needs your decision.",
                Request = request,
                RecipientUserId = request.Period.Item.Department.ManagerId.Value,
                CreatedAt = now,
            };

            _db.Notifications.Add(notification);
        }

        // Status is a concurrency token, so if someone changed it at the same time SaveChanges throws
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone else changed the status after we checked it, so nothing was saved
            return new RenewalResult
            { Error = "Someone else changed this request at the same time. Reload the page and try again." };
        }
        return new RenewalResult { Request = request };
    }

    // the department manager approves the request
    public async Task<RenewalResult> ApproveAsync(int requestId, int userId, ManagerDecisionRequest data)
    {
        RenewalRequest? request = await _db.RenewalRequests.Include(r => r.Period)
            .ThenInclude(p => p.Item)
            .ThenInclude(i => i.Department)
            .SingleOrDefaultAsync(r => r.Id == requestId);

        // only the manager of the item's department can decide (for others the request is not found)
        if (request == null || request.Period.Item.Department.ManagerId != userId)
        {
            return new RenewalResult { NotFound = true };
        }

        if (request.Status != RequestStatus.PendingManagerApproval)
        {
            return new RenewalResult { Error = "This request has already been processed." };
        }

        // for an approved request to be completed, the proposed date must not have passed
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (request.ProposedExpirationDate <= today)
        {
            return new RenewalResult { Error = "The proposed expiration date has passed. Reject the request so a new one can be submitted." };
        }

        request.Status = RequestStatus.Approved;
        DateTime now = DateTime.UtcNow;
        request.DecidedAt = now;

        // save the decision in the request history
        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.Approved,
            FromStatus = RequestStatus.PendingManagerApproval,
            ToStatus = RequestStatus.Approved,
            Comment = data.Comment,
            ActorUserId = userId,
            CreatedAt = now,
        };

        request.Actions.Add(action);

        // notify the employee so they can complete the renewal
        Notification notification = new Notification()
        {
            Type = "RequestApproved",
            Message = $"The renewal request for {request.Period.Item.Name} was approved.",
            Request = request,
            RecipientUserId = request.Period.Item.ResponsibleUserId,
            CreatedAt = now,
        };

        _db.Notifications.Add(notification);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone else changed the status after we checked it, so nothing was saved
            return new RenewalResult
            { Error = "Someone else changed this request at the same time. Reload the page and try again." };
        }
        return new RenewalResult { Request = request };
    }

    // the manager rejects the request, a reason is required
    public async Task<RenewalResult> RejectAsync(int requestId, int userId, ManagerDecisionRequest data)
    {
        RenewalRequest? request = await _db.RenewalRequests.Include(r => r.Period)
            .ThenInclude(p => p.Item)
            .ThenInclude(i => i.Department)
            .SingleOrDefaultAsync(r => r.Id == requestId);

        if (request == null || request.Period.Item.Department.ManagerId != userId)
        {
            return new RenewalResult { NotFound = true };
        }

        // can be rejected while waiting for the manager, while waiting for clarification,
        // or when it is approved (only in the case below)
        if (request.Status != RequestStatus.PendingManagerApproval && request.Status != RequestStatus.ClarificationRequired && request.Status != RequestStatus.Approved)
        {
            return new RenewalResult { Error = "Cannot process the renewal request." };
        }

        // an approved request can only be rejected when it can no longer be completed
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (request.Status == RequestStatus.Approved && request.ProposedExpirationDate > today)
        {
            return new RenewalResult { Error = "An approved request can only be rejected once its proposed expiration date has passed." };
        }

        // the reason is required so the employee knows why
        if (string.IsNullOrWhiteSpace(data.Comment))
        {
            return new RenewalResult { Error = "Reason is required when rejecting a request." };
        }

        // keep the old status for the history record
        RequestStatus oldStatus = request.Status;
        request.Status = RequestStatus.Rejected;
        DateTime now = DateTime.UtcNow;
        request.DecidedAt = now;

        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.Rejected,
            FromStatus = oldStatus,
            ToStatus = RequestStatus.Rejected,
            Comment = data.Comment,
            ActorUserId = userId,
            CreatedAt = now,
        };

        request.Actions.Add(action);

        // notify the employee, they can submit a new request after this
        Notification notification = new Notification()
        {
            Type = "RequestRejected",
            Message = $"The renewal request for {request.Period.Item.Name} was rejected by the manager.",
            Request = request,
            RecipientUserId = request.Period.Item.ResponsibleUserId,
            CreatedAt = now,
        };

        _db.Notifications.Add(notification);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone else changed the status after we checked it, so nothing was saved
            return new RenewalResult
            { Error = "Someone else changed this request at the same time. Reload the page and try again." };
        }
        return new RenewalResult { Request = request };
    }

    // the manager asks the employee one question before deciding
    public async Task<RenewalResult> ClarificationAsync(int requestId, int userId, ManagerDecisionRequest data)
    {
        RenewalRequest? request = await _db.RenewalRequests.Include(r => r.Period)
            .ThenInclude(p => p.Item)
            .ThenInclude(i => i.Department)
            .SingleOrDefaultAsync(r => r.Id == requestId);

        if (request == null || request.Period.Item.Department.ManagerId != userId)
        {
            return new RenewalResult { NotFound = true };
        }

        // managers can only request one clarification for the renewal request 
        RequestAction? requestAction = await _db.RequestActions.Include(r => r.Request)
            .Where(r => r.ActionType == RequestActionType.ClarificationRequested)
            .SingleOrDefaultAsync(r => r.RequestId == requestId);

        if (request.Status != RequestStatus.PendingManagerApproval)
        {
            return new RenewalResult { Error = "This request has already been processed." };
        }

        if (requestAction != null)
        {
            return new RenewalResult { Error = "Clarification has already been requested for this renewal request." };
        }

        if (string.IsNullOrWhiteSpace(data.Comment))
        {
            return new RenewalResult { Error = "Must provide a question for clarification." };
        }

        // the request waits for the employee's answer
        request.Status = RequestStatus.ClarificationRequired;
        DateTime now = DateTime.UtcNow;

        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.ClarificationRequested,
            FromStatus = RequestStatus.PendingManagerApproval,
            ToStatus = RequestStatus.ClarificationRequired,
            Comment = data.Comment,
            ActorUserId = userId,
            CreatedAt = now,
        };

        request.Actions.Add(action);

        // notify the employee to answer
        Notification notification = new Notification()
        {
            Type = "ClarificationRequested",
            Message = $"The manager requested clarification for the renewal request for {request.Period.Item.Name}.",
            Request = request,
            RecipientUserId = request.Period.Item.ResponsibleUserId,
            CreatedAt = now,
        };

        _db.Notifications.Add(notification);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone else changed the status after we checked it, so nothing was saved
            return new RenewalResult
            { Error = "Someone else changed this request at the same time. Reload the page and try again." };
        }
        return new RenewalResult { Request = request };
    }

    // the employee answers the manager's question and the request goes back to the manager
    public async Task<RenewalResult> AnswerClarificationAsync(int requestId, int userId, ClarificationAnswerRequest data)
    {
        RenewalRequest? request = await _db.RenewalRequests.Include(r => r.Period)
            .ThenInclude(p => p.Item)
            .ThenInclude(i => i.Department)
            .SingleOrDefaultAsync(r => r.Id == requestId);

        // only the responsible employee can answer
        if (request == null || request.Period.Item.ResponsibleUserId != userId)
        {
            return new RenewalResult { NotFound = true };
        }

        if (request.Status != RequestStatus.ClarificationRequired)
        {
            return new RenewalResult { Error = "This request has already been processed." };
        }

        if (string.IsNullOrWhiteSpace(data.Answer))
        {
            return new RenewalResult { Error = "Must provide an answer for clarification." };
        }

        request.Status = RequestStatus.PendingManagerApproval;
        DateTime now = DateTime.UtcNow;

        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.ClarificationProvided,
            FromStatus = RequestStatus.ClarificationRequired,
            ToStatus = RequestStatus.PendingManagerApproval,
            Comment = data.Answer,
            ActorUserId = userId,
            CreatedAt = now,
        };

        request.Actions.Add(action);

        // notify the manager that the answer is there
        if (request.Period.Item.Department.ManagerId != null)
        {
            Notification notification = new Notification()
            {
                Type = "ClarificationProvided",
                Message = $"The employee provided clarification for {request.Period.Item.Name}.",
                Request = request,
                RecipientUserId = request.Period.Item.Department.ManagerId.Value,
                CreatedAt = now,
            };

            _db.Notifications.Add(notification);
        }
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone else changed the status after we checked it, so nothing was saved
            return new RenewalResult
            { Error = "Someone else changed this request at the same time. Reload the page and try again." };
        }
        return new RenewalResult { Request = request };
    }

    // the employee completes an approved request, this creates the new lifecycle period
    // and moves the item back to Active or Expiring Soon
    public async Task<RenewalResult> CompleteAsync(int requestId, int userId)
    {
        DateTime now = DateTime.UtcNow;
        // get today's date 
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // include the category as it is needed for setting the lifecycle state after the renewal is completed 
        RenewalRequest? request = await _db.RenewalRequests.
            Include(r => r.Period)
                .ThenInclude(p => p.Item)
                .ThenInclude(i => i.Category)
            .Include(r => r.Period)
                .ThenInclude(p => p.Item)
                .ThenInclude(i => i.Department)
            .SingleOrDefaultAsync(r => r.Id == requestId);

        // only the responsible employee can complete it
        if (request == null || request.Period.Item.ResponsibleUserId != userId)
        {
            return new RenewalResult { NotFound = true };
        }

        if (request.Status != RequestStatus.Approved)
        {
            return new RenewalResult { Error = "This request has not been approved or has already been processed." };
        }

        // the new period must be valid
        // the new expiration date must be after today
        if (request.ProposedExpirationDate <= today)
        {
            return new RenewalResult { Error = "The proposed date must be later than today." };
        }

        request.Status = RequestStatus.Completed;

        request.CompletedAt = now;
        // remember the old state 
        LifecycleState oldState = request.Period.Item.LifecycleState;

        // calculate how many days are left until expiration
        int daysLeft = request.ProposedExpirationDate.DayNumber - today.DayNumber;
        // find the new state based on the days left until expiration and the item's warning period days
        LifecycleState newState = daysLeft <= request.Period.Item.Category.WarningPeriodDays
            ? LifecycleState.ExpiringSoon
            : LifecycleState.Active;

        RequestAction action = new RequestAction
        {
            ActionType = RequestActionType.Completed,
            FromStatus = RequestStatus.Approved,
            ToStatus = RequestStatus.Completed,
            ActorUserId = userId,
            CreatedAt = now,
        };

        request.Actions.Add(action);

        // send a notification to the department manager that the renewal has been completed 
        if (request.Period.Item.Department.ManagerId != null)
        {
            Notification notification = new Notification()
            {
                Type = "RenewalCompleted",
                Message = $"Renewal for {request.Period.Item.Name} has been completed.",
                Request = request,
                RecipientUserId = request.Period.Item.Department.ManagerId.Value,
                CreatedAt = now,
            };
            _db.Notifications.Add(notification);
        }

        // the day after the current period ends
        DateOnly daysAfterOld = request.Period.ExpirationDate.AddDays(1);

        LifecyclePeriod period = new LifecyclePeriod()
        {
            PeriodNumber = request.Period.PeriodNumber + 1,
            // the start date of the new period is a day after the end of the current period
            // or today if today's date is later than the expiration date
            StartDate = daysAfterOld > today ? daysAfterOld : today,
            ExpirationDate = request.ProposedExpirationDate,
            Cost = request.ProposedCost,
            CreatedAt = now,
            ItemId = request.Period.Item.Id,
            CreatedFromRequestId = request.Id,
        };

        // add the period 
        request.Period.Item.Periods.Add(period);

        // set the item's period to the new period
        request.Period.Item.CurrentPeriod = period;

        // set item's EscalatedAt to null 
        request.Period.Item.EscalatedAt = null;

        // set the item's lifecycle state to the new state
        request.Period.Item.LifecycleState = newState;

        request.Period.Item.StateChangedAt = now;

        // add the record to item's history 
        ItemStateHistory history = new ItemStateHistory()
        {
            FromState = oldState,
            // state is set based on the number of days left until expiration 
            ToState = newState,
            ChangedAt = now,
            ItemId = request.Period.Item.Id,
            ChangedByUserId = userId,
            Reason = "Renewal completed"
        };

        _db.ItemStateHistory.Add(history);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone else changed the status after we checked it, so nothing was saved
            return new RenewalResult
            { Error = "Someone else changed this request at the same time. Reload the page and try again." };
        }
        return new RenewalResult { Request = request };
    }
}