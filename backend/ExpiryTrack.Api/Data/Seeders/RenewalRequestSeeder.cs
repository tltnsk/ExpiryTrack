using ExpiryTrack.Api.Models;
using ExpiryTrack.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ExpiryTrack.Api.Data.Seeders;

public static class RenewalRequestSeeder
{
    public static async Task SeedAsync(AppDbContext db, List<Item> demoItems)
    {
        var categories = await db.Categories.ToDictionaryAsync(c => c.Id);
        var employee = await db.Users.SingleAsync(u => u.Email == "employee@test.com");
        var manager = await db.Users.SingleAsync(u => u.Email == "manager@test.com");
        var finance = await db.Users.SingleAsync(u => u.Email == "finance@test.com");
        var now = DateTime.UtcNow;

        // waiting for the manager 
        var microsoft = FindItem(demoItems, "Microsoft 365 Business");
        Submit(db, microsoft, categories[microsoft.CategoryId], employee, manager, finance, 2500,
            "All 20 licences are still used by the IT team.", now.AddDays(-1));

        // waiting for finance (leases need a financial review)
        var lease = FindItem(demoItems, "Office lease Sofia HQ");
        Submit(db, lease, categories[lease.CategoryId], employee, manager, finance, 38000,
            "The rent increases by about 5% from next year.", now.AddDays(-2));

        // clarification required: finance reviewed it, then the manager asked a question
        var insurance = FindItem(demoItems, "Company car insurance");
        var insuranceRequest = Submit(db, insurance, categories[insurance.CategoryId], employee, manager, finance, 1950,
            "Same coverage as this year.", now.AddDays(-6));
        FinanceReview(db, insuranceRequest, insurance, finance, manager, FinancialRecommendation.Approve,
            "The price is in line with last year.", now.AddDays(-4));
        RequestClarification(db, insuranceRequest, insurance, manager,
            "Did you compare offers from other insurers?", now.AddDays(-2));

        // approved, so the employee can complete it 
        var ssl = FindItem(demoItems, "SSL certificate for company website");
        var sslRequest = Submit(db, ssl, categories[ssl.CategoryId], employee, manager, finance, 300,
            "The website is not reachable over HTTPS without the certificate.", now.AddDays(-3));
        Approve(db, sslRequest, ssl, manager, "Approved, please renew it this week.", now.AddDays(-2));

        // rejected before the item expired
        var backup = FindItem(demoItems, "Cloud backup service");
        var backupRequest = Submit(db, backup, categories[backup.CategoryId], employee, manager, finance, 1500,
            "Backups of the file server.", now.AddDays(-20));
        Reject(db, backupRequest, backup, manager, "The backups are moving to the new server provider.", now.AddDays(-18));

        await db.SaveChangesAsync();

        // renewals completed last year, so the demo has items with two periods
        var adobe = FindItem(demoItems, "Adobe Creative Cloud");
        await AddPastRenewalAsync(db, adobe, categories[adobe.CategoryId], employee, manager, finance, 1200, daysLate: 0);

        var serverInsurance = FindItem(demoItems, "Server room insurance");
        await AddPastRenewalAsync(db, serverInsurance, categories[serverInsurance.CategoryId], employee, manager, finance, 2000, daysLate: 0);

        var zoom = FindItem(demoItems, "Zoom Workplace");
        await AddPastRenewalAsync(db, zoom, categories[zoom.CategoryId], employee, manager, finance, 850, daysLate: 6);

        // a request that was closed automatically because the item expired before decision
        var laptop = FindItem(demoItems, "Laptop leasing agreement");
        AddClosedByExpiry(db, laptop, categories[laptop.CategoryId], employee, 8800);

        // a few requests in the other departments
        var rachel = await db.Users.SingleAsync(u => u.Email == "rachel.williams@test.com");
        var andrew = await db.Users.SingleAsync(u => u.Email == "andrew.cope@test.com");
        var matt = await db.Users.SingleAsync(u => u.Email == "matt.davis@test.com");
        var kate = await db.Users.SingleAsync(u => u.Email == "kate.taylor@test.com");
        var marc = await db.Users.SingleAsync(u => u.Email == "marc.anderson@test.com");
        var alex = await db.Users.SingleAsync(u => u.Email == "alex.turner@test.com");
        var sophie = await db.Users.SingleAsync(u => u.Email == "sophie.clark@test.com");
        var peter = await db.Users.SingleAsync(u => u.Email == "peter.white@test.com");
        var john = await db.Users.SingleAsync(u => u.Email == "john.brown@test.com");

        // Marketing: waiting for finance
        var marcItem = await FindGeneratedItemAsync(db, marc, reviewCategory: true);
        if (marcItem != null)
        {
            Submit(db, marcItem, categories[marcItem.CategoryId], marc, rachel, finance, NewCost(marcItem),
                "The provider raised the price by about 5%.", now.AddDays(-1));
        }

        // Sales: waiting for finance
        var alexItem = await FindGeneratedItemAsync(db, alex, reviewCategory: true);
        if (alexItem != null)
        {
            Submit(db, alexItem, categories[alexItem.CategoryId], alex, andrew, finance, NewCost(alexItem),
                "Needed for the sales team's company cars.", now.AddDays(-3));
        }

        // Operations: approved, waiting for the employee to complete it
        var sophieItem = await FindGeneratedItemAsync(db, sophie, reviewCategory: false);
        if (sophieItem != null)
        {
            var sophieRequest = Submit(db, sophieItem, categories[sophieItem.CategoryId], sophie, matt, finance,
                NewCost(sophieItem), "The warehouse depends on this service.", now.AddDays(-5));
            Approve(db, sophieRequest, sophieItem, matt, "Approved, please renew it before it expires.", now.AddDays(-4));
        }

        // HR: the manager asked a question
        var peterItem = await FindGeneratedItemAsync(db, peter, reviewCategory: false);
        if (peterItem != null)
        {
            var peterRequest = Submit(db, peterItem, categories[peterItem.CategoryId], peter, kate, finance,
                NewCost(peterItem), "Same plan as last year.", now.AddDays(-4));
            RequestClarification(db, peterRequest, peterItem, kate, "Is there a cheaper plan for fewer users?", now.AddDays(-2));
        }

        // IT: rejected by the manager
        var johnItem = await FindGeneratedItemAsync(db, john, reviewCategory: false);
        if (johnItem != null)
        {
            var johnRequest = Submit(db, johnItem, categories[johnItem.CategoryId], john, manager, finance,
                NewCost(johnItem), "The team would like to keep it.", now.AddDays(-6));
            Reject(db, johnRequest, johnItem, manager, "We are moving to a different tool next year.", now.AddDays(-5));
        }

        // IT: two more for the test manager, one waiting for the decision and one waiting for finance
        var johnItem2 = await FindGeneratedItemAsync(db, john, reviewCategory: false);
        if (johnItem2 != null)
        {
            Submit(db, johnItem2, categories[johnItem2.CategoryId], john, manager, finance, NewCost(johnItem2),
                "The team uses it every day.", now.AddDays(-1));
        }

        var johnItem3 = await FindGeneratedItemAsync(db, john, reviewCategory: true);
        if (johnItem3 != null)
        {
            Submit(db, johnItem3, categories[johnItem3.CategoryId], john, manager, finance, NewCost(johnItem3),
                "The servers are stored there and there is no other space.", now.AddDays(-2));
        }

        await db.SaveChangesAsync();
    }

    // turns a demo item into one that was renewed once in the past
    // the item's current period becomes period 2, created from a completed request for an older period 1
    // daysLate = 0: renewed before the old period ended, otherwise renewed that many days after it expired
    private static async Task AddPastRenewalAsync(AppDbContext db, Item item, Category category, User employee, User manager,
        User finance, decimal oldCost, int daysLate)
    {
        var current = item.CurrentPeriod!;

        // the current period becomes number 2 first, so that the old period can be number 1
        current.PeriodNumber = 2;
        await db.SaveChangesAsync();

        // the old period ended the day before the current one started, or earlier if the renewal was late
        DateOnly oldExpiration = current.StartDate.AddDays(-1 - daysLate);
        var oldPeriod = new LifecyclePeriod
        {
            ItemId = item.Id,
            PeriodNumber = 1,
            StartDate = oldExpiration.AddYears(-1),
            ExpirationDate = oldExpiration,
            Cost = oldCost,
            CreatedAt = oldExpiration.AddYears(-1).ToDateTime(new TimeOnly(9, 0)),
        };
        db.LifecyclePeriods.Add(oldPeriod);

        // the request was submitted during the warning period of the old period
        DateTime submittedAt = oldExpiration.AddDays(-15).ToDateTime(new TimeOnly(10, 0));
        DateTime decidedAt = submittedAt.AddDays(3);
        // on time: completed a few days before the old period ended, so the new period starts the day after it
        // late: completed on the day the new period starts
        DateTime completedAt = daysLate == 0
            ? oldExpiration.AddDays(-5).ToDateTime(new TimeOnly(11, 0))
            : current.StartDate.ToDateTime(new TimeOnly(11, 0));

        bool needsReview = category.RequiresFinancialReview &&
                           (category.FinanceReviewThreshold == null || current.Cost >= category.FinanceReviewThreshold);

        var request = new RenewalRequest
        {
            Status = RequestStatus.Completed,
            NeedsFinancialReview = needsReview,
            ProposedExpirationDate = current.ExpirationDate,
            ProposedCost = current.Cost,
            Justification = "The item is still needed for the next year.",
            Period = oldPeriod,
            RequestedByUserId = employee.Id,
            SubmittedAt = submittedAt,
            DecidedAt = decidedAt,
            CompletedAt = completedAt,
        };

        var firstStatus = needsReview ? RequestStatus.PendingFinancialReview : RequestStatus.PendingManagerApproval;
        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Submitted,
            FromStatus = null,
            ToStatus = firstStatus,
            ActorUserId = employee.Id,
            CreatedAt = submittedAt,
        });
        if (needsReview)
        {
            request.Actions.Add(new RequestAction
            {
                ActionType = RequestActionType.FinanceReviewed,
                FromStatus = RequestStatus.PendingFinancialReview,
                ToStatus = RequestStatus.PendingManagerApproval,
                FinancialRecommendation = FinancialRecommendation.Approve,
                Comment = "The new price is about 10% higher, which is acceptable.",
                ActorUserId = finance.Id,
                CreatedAt = submittedAt.AddDays(1),
            });
        }
        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Approved,
            FromStatus = RequestStatus.PendingManagerApproval,
            ToStatus = RequestStatus.Approved,
            Comment = "Approved.",
            ActorUserId = manager.Id,
            CreatedAt = decidedAt,
        });
        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Completed,
            FromStatus = RequestStatus.Approved,
            ToStatus = RequestStatus.Completed,
            ActorUserId = employee.Id,
            CreatedAt = completedAt,
        });
        db.RenewalRequests.Add(request);

        // the current period was created by this request
        current.CreatedFromRequest = request;
        current.CreatedAt = completedAt;

        // the item was created at the start of the old period
        DateTime createdAt = oldPeriod.CreatedAt;
        item.CreatedAt = createdAt;
        var createdEntry = db.ItemStateHistory.Local.Single(h => h.ItemId == item.Id && h.FromState == null);
        createdEntry.ChangedAt = createdAt;

        // the history of the old period: expiring soon, (expired,) then renewed
        DateTime expiringSoonAt = oldExpiration.AddDays(-category.WarningPeriodDays).ToDateTime(new TimeOnly(0, 5));
        AddHistory(db, item, LifecycleState.Active, LifecycleState.ExpiringSoon, null, "Item expiring soon.", expiringSoonAt);
        var stateBeforeRenewal = LifecycleState.ExpiringSoon;
        if (daysLate > 0)
        {
            AddHistory(db, item, LifecycleState.ExpiringSoon, LifecycleState.Expired, null,
                "Item expired without being renewed.", oldExpiration.AddDays(1).ToDateTime(new TimeOnly(0, 5)));
            stateBeforeRenewal = LifecycleState.Expired;
        }
        AddHistory(db, item, stateBeforeRenewal, LifecycleState.Active, employee.Id, "Renewal completed", completedAt);
    }

    // a request for an expired item that was never decided, so the daily check closed it,
    private static void AddClosedByExpiry(AppDbContext db, Item item, Category category, User employee, decimal cost)
    {
        var period = item.CurrentPeriod!;
        DateTime submittedAt = period.ExpirationDate.AddDays(-10).ToDateTime(new TimeOnly(10, 0));
        DateTime closedAt = period.ExpirationDate.AddDays(1).ToDateTime(new TimeOnly(0, 5));

        bool needsReview = category.RequiresFinancialReview &&
                           (category.FinanceReviewThreshold == null || cost >= category.FinanceReviewThreshold);
        var firstStatus = needsReview ? RequestStatus.PendingFinancialReview : RequestStatus.PendingManagerApproval;

        var request = new RenewalRequest
        {
            Status = RequestStatus.Rejected,
            NeedsFinancialReview = needsReview,
            ProposedExpirationDate = period.ExpirationDate.AddYears(1),
            ProposedCost = cost,
            Justification = "The laptops are still used by the developers.",
            PeriodId = period.Id,
            RequestedByUserId = employee.Id,
            SubmittedAt = submittedAt,
            DecidedAt = closedAt,
        };
        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Submitted,
            FromStatus = null,
            ToStatus = firstStatus,
            ActorUserId = employee.Id,
            CreatedAt = submittedAt,
        });
        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.ClosedByExpiry,
            FromStatus = firstStatus,
            ToStatus = RequestStatus.Rejected,
            Comment = "Item expired before renewal was completed",
            ActorUserId = null,
            CreatedAt = closedAt,
        });
        db.RenewalRequests.Add(request);

        item.CreatedAt = period.StartDate.ToDateTime(new TimeOnly(9, 0));
        foreach (var entry in db.ItemStateHistory.Local.Where(h => h.ItemId == item.Id))
        {
            if (entry.FromState == null)
                entry.ChangedAt = item.CreatedAt;
            if (entry.ToState == LifecycleState.ExpiringSoon)
                entry.ChangedAt = period.ExpirationDate.AddDays(-category.WarningPeriodDays).ToDateTime(new TimeOnly(0, 5));
            if (entry.ToState == LifecycleState.Expired)
                entry.ChangedAt = closedAt;
        }
    }

    // a state change in the item's history
    private static void AddHistory(AppDbContext db, Item item, LifecycleState from, LifecycleState to, int? userId, string reason, DateTime changedAt)
    {
        db.ItemStateHistory.Add(new ItemStateHistory
        {
            ItemId = item.Id,
            FromState = from,
            ToState = to,
            ChangedByUserId = userId,
            Reason = reason,
            ChangedAt = changedAt,
        });
    }

    private static Item FindItem(List<Item> demoItems, string name)
    {
        return demoItems.Single(i => i.Name == name);
    }

    // the first expiring soon or expired item of an employee that has no request yet,
    private static async Task<Item?> FindGeneratedItemAsync(AppDbContext db, User employee, bool reviewCategory)
    {
        // save the requests added so far, so that an item that already got one is not chosen again
        await db.SaveChangesAsync();

        return await db.Items
            .Include(i => i.CurrentPeriod)
            .Where(i => i.ResponsibleUserId == employee.Id
                        && (i.LifecycleState == LifecycleState.ExpiringSoon || i.LifecycleState == LifecycleState.Expired)
                        && i.Category.RequiresFinancialReview == reviewCategory
                        && (!reviewCategory || i.Category.FinanceReviewThreshold == null)
                        && !db.RenewalRequests.Any(r => r.Period.ItemId == i.Id))
            .OrderBy(i => i.Id)
            .FirstOrDefaultAsync();
    }

    // the proposed cost
    private static decimal NewCost(Item item)
    {
        return Math.Round((item.CurrentPeriod!.Cost ?? 500) * 1.05m, 0);
    }

    // creates a submitted request
    private static RenewalRequest Submit(AppDbContext db, Item item, Category category, User employee, User manager, User finance,
        decimal cost, string justification, DateTime submittedAt)
    {
        // the same rule as the application
        if (item.LifecycleState != LifecycleState.ExpiringSoon && item.LifecycleState != LifecycleState.Expired)
            throw new InvalidOperationException($"{item.Name} must be expiring soon or expired to get a renewal request.");

        bool needsReview = category.RequiresFinancialReview &&
                           (category.FinanceReviewThreshold == null || cost >= category.FinanceReviewThreshold);
        var status = needsReview ? RequestStatus.PendingFinancialReview : RequestStatus.PendingManagerApproval;

        var request = new RenewalRequest
        {
            Status = status,
            NeedsFinancialReview = needsReview,
            ProposedExpirationDate = item.CurrentPeriod!.ExpirationDate.AddYears(1),
            ProposedCost = cost,
            Justification = justification,
            PeriodId = item.CurrentPeriod.Id,
            RequestedByUserId = employee.Id,
            SubmittedAt = submittedAt,
        };

        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Submitted,
            FromStatus = null,
            ToStatus = status,
            ActorUserId = employee.Id,
            CreatedAt = submittedAt,
        });
        db.RenewalRequests.Add(request);

        if (needsReview)
        {
            Notify(db, request, finance.Id, "RequestSubmitted",
                $"A renewal request for {item.Name} was submitted and needs financial review.", submittedAt);
        }
        else
        {
            Notify(db, request, manager.Id, "RequestSubmitted",
                $"A renewal request for {item.Name} was submitted and needs your decision.", submittedAt);
        }

        return request;
    }

    private static void FinanceReview(AppDbContext db, RenewalRequest request, Item item, User finance, User manager,
        FinancialRecommendation recommendation, string comment, DateTime reviewedAt)
    {
        CheckStatus(request, RequestStatus.PendingFinancialReview);
        request.Status = RequestStatus.PendingManagerApproval;

        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.FinanceReviewed,
            FromStatus = RequestStatus.PendingFinancialReview,
            ToStatus = RequestStatus.PendingManagerApproval,
            FinancialRecommendation = recommendation,
            Comment = comment,
            ActorUserId = finance.Id,
            CreatedAt = reviewedAt,
        });

        Notify(db, request, manager.Id, "RequestReviewed",
            $"{item.Name} has been reviewed by finance and needs your decision.", reviewedAt);
    }

    private static void RequestClarification(AppDbContext db, RenewalRequest request, Item item, User manager,
        string question, DateTime askedAt)
    {
        CheckStatus(request, RequestStatus.PendingManagerApproval);
        request.Status = RequestStatus.ClarificationRequired;

        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.ClarificationRequested,
            FromStatus = RequestStatus.PendingManagerApproval,
            ToStatus = RequestStatus.ClarificationRequired,
            Comment = question,
            ActorUserId = manager.Id,
            CreatedAt = askedAt,
        });

        Notify(db, request, item.ResponsibleUserId, "ClarificationRequested",
            $"The manager requested clarification for the renewal request for {item.Name}.", askedAt);
    }

    private static void Approve(AppDbContext db, RenewalRequest request, Item item, User manager, string comment, DateTime decidedAt)
    {
        CheckStatus(request, RequestStatus.PendingManagerApproval);
        request.Status = RequestStatus.Approved;
        request.DecidedAt = decidedAt;

        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Approved,
            FromStatus = RequestStatus.PendingManagerApproval,
            ToStatus = RequestStatus.Approved,
            Comment = comment,
            ActorUserId = manager.Id,
            CreatedAt = decidedAt,
        });

        Notify(db, request, item.ResponsibleUserId, "RequestApproved",
            $"The renewal request for {item.Name} was approved.", decidedAt);
    }

    private static void Reject(AppDbContext db, RenewalRequest request, Item item, User manager, string reason, DateTime decidedAt)
    {
        CheckStatus(request, RequestStatus.PendingManagerApproval);
        request.Status = RequestStatus.Rejected;
        request.DecidedAt = decidedAt;

        request.Actions.Add(new RequestAction
        {
            ActionType = RequestActionType.Rejected,
            FromStatus = RequestStatus.PendingManagerApproval,
            ToStatus = RequestStatus.Rejected,
            Comment = reason,
            ActorUserId = manager.Id,
            CreatedAt = decidedAt,
        });

        Notify(db, request, item.ResponsibleUserId, "RequestRejected",
            $"The renewal request for {item.Name} was rejected by the manager.", decidedAt);
    }

    // stops the seeder if the steps are in the wrong order, e.g. a finance review on a request that doesn't need one
    private static void CheckStatus(RenewalRequest request, RequestStatus expected)
    {
        if (request.Status != expected)
            throw new InvalidOperationException($"The request is {request.Status}, but this step needs {expected}.");
    }

    private static void Notify(AppDbContext db, RenewalRequest request, int recipientUserId, string type, string message, DateTime createdAt)
    {
        db.Notifications.Add(new Notification
        {
            Type = type,
            Message = message,
            Request = request,
            RecipientUserId = recipientUserId,
            CreatedAt = createdAt,
        });
    }
}