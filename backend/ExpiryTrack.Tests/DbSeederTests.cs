using Microsoft.EntityFrameworkCore;
using ExpiryTrack.Api.Data;
using ExpiryTrack.Api.Models;
using ExpiryTrack.Api.Models.Enums;

namespace ExpiryTrack.Tests;

public class DbSeederTests
{
    [Fact]
    public async Task SeedAsync_EmptyDatabase_CreatesDemoData()
    {
        using var db = TestData.CreateEmptyDb();

        await DbSeeder.SeedAsync(db, generatedItems: 20);

        Assert.Equal(15, db.Users.Count());
        Assert.Equal(4, db.Roles.Count());
        Assert.Equal(5, db.Departments.Count());
        Assert.Equal(5, db.Categories.Count());
        Assert.Equal(35, db.Items.Count());
        Assert.Equal(13, db.RenewalRequests.Count());
        Assert.Equal(26, db.RequestActions.Count());
        Assert.All(db.Departments.ToList(), d => Assert.NotNull(d.ManagerId));
    }

    [Fact]
    public async Task SeedAsync_DemoRequests_HaveExpectedStatuses()
    {
        using var db = TestData.CreateEmptyDb();

        await DbSeeder.SeedAsync(db, generatedItems: 20);
        List<RenewalRequest> requests = db.RenewalRequests
            .Include(r => r.Period)
            .ThenInclude(p => p.Item)
            .ToList();

        RenewalRequest microsoft = requests.Single(r => r.Period.Item.Name == "Microsoft 365 Business");
        Assert.Equal(RequestStatus.PendingManagerApproval, microsoft.Status);

        RenewalRequest officeLease = requests.Single(r => r.Period.Item.Name == "Office lease Sofia HQ");
        Assert.Equal(RequestStatus.PendingFinancialReview, officeLease.Status);

        RenewalRequest insurance = requests.Single(r => r.Period.Item.Name == "Company car insurance");
        Assert.Equal(RequestStatus.ClarificationRequired, insurance.Status);

        RenewalRequest certificate = requests.Single(r => r.Period.Item.Name == "SSL certificate for company website");
        Assert.Equal(RequestStatus.Approved, certificate.Status);

        RenewalRequest cloud = requests.Single(r => r.Period.Item.Name == "Cloud backup service");
        Assert.Equal(RequestStatus.Rejected, cloud.Status);

        // renewed last year: the request for period 1 created the current period 2
        RenewalRequest adobe = requests.Single(r => r.Period.Item.Name == "Adobe Creative Cloud");
        Assert.Equal(RequestStatus.Completed, adobe.Status);
        Assert.Equal(1, adobe.Period.PeriodNumber);
        LifecyclePeriod adobeCurrent = db.LifecyclePeriods.Single(p => p.Id == adobe.Period.Item.CurrentPeriodId);
        Assert.Equal(2, adobeCurrent.PeriodNumber);
        Assert.Equal(adobe.Id, adobeCurrent.CreatedFromRequestId);
        // the new period starts the day after the old one ended
        Assert.Equal(adobe.Period.ExpirationDate.AddDays(1), adobeCurrent.StartDate);

        // renewed 6 days after the old period ended
        RenewalRequest zoom = requests.Single(r => r.Period.Item.Name == "Zoom Workplace");
        LifecyclePeriod zoomCurrent = db.LifecyclePeriods.Single(p => p.Id == zoom.Period.Item.CurrentPeriodId);
        Assert.Equal(zoom.Period.ExpirationDate.AddDays(7), zoomCurrent.StartDate);

        RenewalRequest laptop = requests.Single(r => r.Period.Item.Name == "Laptop leasing agreement");
        Assert.Equal(RequestStatus.Rejected, laptop.Status);
        Assert.Contains(db.RequestActions.ToList(), a => a.RequestId == laptop.Id && a.ActionType == RequestActionType.ClosedByExpiry);
    }

    [Fact]
    public async Task SeedAsync_RunTwice_SeedsOnlyOnce()
    {
        using var db = TestData.CreateEmptyDb();

        await DbSeeder.SeedAsync(db, generatedItems: 20);
        await DbSeeder.SeedAsync(db, generatedItems: 20);

        Assert.Equal(15, db.Users.Count());
        Assert.Equal(4, db.Roles.Count());
        Assert.Equal(5, db.Departments.Count());
        Assert.Equal(5, db.Categories.Count());
        Assert.Equal(35, db.Items.Count());
        Assert.Equal(13, db.RenewalRequests.Count());
        Assert.Equal(26, db.RequestActions.Count());
        Assert.All(db.Departments.ToList(), d => Assert.NotNull(d.ManagerId));
    }
}