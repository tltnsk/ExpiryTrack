using Microsoft.EntityFrameworkCore;
using ExpiryTrack.Api.Data;
using ExpiryTrack.Api.Models;
using ExpiryTrack.Api.Models.Enums;

namespace ExpiryTrack.Api.Services;

// the daily expiration check
// ExpirationJob calls it once a day
public class ExpirationService
{
    private readonly AppDbContext _db;

    public ExpirationService(AppDbContext db)
    {
        _db = db;
    }

    // checks every item and moves it to the next state if needed
    public async Task RunCheckAsync(DateOnly today)
    {
        // only Active and Expiring Soon items can change, Expired and Cancelled are skipped
        List<Item> items = await _db.Items.Where(i =>
            i.LifecycleState.Equals(LifecycleState.Active) || i.LifecycleState.Equals(LifecycleState.ExpiringSoon))
            .Include(i => i.CurrentPeriod)
            .Include(i => i.Category)
            .Include(i => i.Department)
            .ToListAsync();


        foreach (var item in items)
        {
            // how many days are left until the current period ends
            int daysLeft = item.CurrentPeriod!.ExpirationDate.DayNumber - today.DayNumber;
            if (daysLeft < 0)
            // if the expiration date has passed, the item becomes Expired
            // needs to be daysLeft < 0 so that the system can catch up after not being open for a while
            {
                var now = DateTime.UtcNow;
                var oldState = item.LifecycleState;
                item.LifecycleState = LifecycleState.Expired;
                item.StateChangedAt = now;

                // save the state change in the item history
                // ChangedByUserId is null because the system made the change
                _db.ItemStateHistory.Add(new ItemStateHistory
                {
                    ItemId = item.Id,
                    FromState = oldState,
                    ToState = LifecycleState.Expired,
                    ChangedByUserId = null,
                    Reason = "Item expired without being renewed.",
                    ChangedAt = now,
                }
                );

                // if a request for this period is still waiting (review, approval or clarification),
                // it can't be renewed in time anymore, so the system closes it
                // an Approved request is not closed, the employee can still complete it
                RenewalRequest? request = await _db.RenewalRequests
                    .Where(r => r.PeriodId == item.CurrentPeriodId)
                    .Where(r => r.Status == RequestStatus.ClarificationRequired
                                || r.Status == RequestStatus.PendingFinancialReview ||
                                r.Status == RequestStatus.PendingManagerApproval)
                    .FirstOrDefaultAsync();

                if (request != null)
                {
                    var oldStatus = request.Status;
                    request.Status = RequestStatus.Rejected;
                    request.DecidedAt = now;

                    // save it in the request history
                    // ActorUserId is null because the system did it
                    _db.RequestActions.Add(new RequestAction
                    {
                        RequestId = request.Id,
                        ActionType = RequestActionType.ClosedByExpiry,
                        FromStatus = oldStatus,
                        ToStatus = RequestStatus.Rejected,
                        ActorUserId = null,
                        Comment = "Item expired before renewal was completed",
                        CreatedAt = now,
                    });
                }

                // notify responsible employee and department manager for the expiration
                _db.Notifications.Add(new Notification
                {
                    Type = "ItemExpired",
                    Message = $"{item.Name} expired on {item.CurrentPeriod.ExpirationDate.ToString("dd MMM yyyy")}.",
                    IsRead = false,
                    RecipientUserId = item.ResponsibleUserId,
                    RequestId = null,
                    ItemId = item.Id,
                    CreatedAt = now
                });

                // notify the department manager too
                if (item.Department.ManagerId != null)
                {
                    _db.Notifications.Add(new Notification
                    {
                        Type = "ItemExpired",
                        Message = $"{item.Name} expired on {item.CurrentPeriod.ExpirationDate.ToString("dd MMM yyyy")}.",
                        IsRead = false,
                        RecipientUserId = item.Department.ManagerId.Value,
                        RequestId = null,
                        ItemId = item.Id,
                        CreatedAt = now
                    });
                }
                // save everything for this item at once
                await _db.SaveChangesAsync();
            }

            // if an active item is inside its warning period, it becomes Expiring Soon
            else if (item.LifecycleState.Equals(LifecycleState.Active) && daysLeft <= item.Category.WarningPeriodDays)
            {
                var now = DateTime.UtcNow;

                item.LifecycleState = LifecycleState.ExpiringSoon;
                item.StateChangedAt = now;

                // save the state change in the history
                _db.ItemStateHistory.Add(new ItemStateHistory
                {
                    ItemId = item.Id,
                    FromState = LifecycleState.Active,
                    ToState = LifecycleState.ExpiringSoon,
                    ChangedByUserId = null,
                    Reason = "Item expiring soon.",
                    ChangedAt = now,
                });

                // notify the responsible employee so they can submit a renewal request
                _db.Notifications.Add(new Notification
                {
                    Type = "ItemExpiringSoon",
                    Message = $"{item.Name} is expiring soon.",
                    IsRead = false,
                    RecipientUserId = item.ResponsibleUserId,
                    RequestId = null,
                    ItemId = item.Id,
                    CreatedAt = now
                });

                await _db.SaveChangesAsync();
            }
            // escalation: the item is Expiring Soon, half of the warning period has passed
            // and the manager was not warned yet (EscalatedAt == null, so it happens only once per period)
            else if (item.LifecycleState == LifecycleState.ExpiringSoon && item.EscalatedAt == null &&
                     daysLeft <= item.Category.WarningPeriodDays / 2)
            {
                // check if someone already submitted a request for this period that is still open
                bool openRequest = await _db.RenewalRequests
                        .Where(r => r.PeriodId == item.CurrentPeriodId)
                        .Where(r => r.Status != RequestStatus.Rejected && r.Status != RequestStatus.Completed)
                        .AnyAsync();

                // if the employee hasn't submitted a renewal requests for the item 
                // and half of the renewal period has passed notify the manager
                if (!openRequest && item.Department.ManagerId != null)
                {
                    DateTime now = DateTime.UtcNow;
                    _db.Notifications.Add(new Notification
                    {
                        Type = "Escalation",
                        Message = $"{item.Name} expires on {item.CurrentPeriod.ExpirationDate.ToString("dd MMM yyyy")} and no renewal request has been submitted yet.",
                        IsRead = false,
                        RecipientUserId = item.Department.ManagerId.Value,
                        RequestId = null,
                        ItemId = item.Id,
                        CreatedAt = now
                    });

                    // remember that the manager was already warned, so it is not sent again every day
                    item.EscalatedAt = now;
                }

                await _db.SaveChangesAsync();
            }
        }
    }
}