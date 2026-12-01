using System.Text;
using ExpiryTrack.Api.Controllers;
using ExpiryTrack.Api.Data;
using ExpiryTrack.Api.DTO;
using ExpiryTrack.Api.Models;
using ExpiryTrack.Api.Models.Enums;
using ExpiryTrack.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ExpiryTrack.Tests;

public class ItemsControllerActionsTests
{
    private static ItemsController MakeController(AppDbContext db, int userId)
    {
        var controller = new ItemsController(db, new ItemService(db));
        TestData.SetUser(controller, userId);
        return controller;
    }

    private static List<ItemResponse> ListOf(IActionResult result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        return Assert.IsType<List<ItemResponse>>(ok.Value);
    }

    [Fact]
    public async Task GetAll_EachRoleSeesTheRightItems()
    {
        using var db = TestData.CreateDb();
        var manager = new User { FirstName = "Maria", LastName = "Manager", Email = "maria@test.com", RoleId = 3 };
        var mine = TestData.AddItem(db, LifecycleState.ExpiringSoon, 10, manager: manager);
        var other = TestData.AddItem(db, LifecycleState.Active, 100);
        other.CurrentPeriod!.Cost = 500;
        db.SaveChanges();
        var admin = TestData.AddUser(db, roleId: 1);
        var finance = TestData.AddUser(db, roleId: 4);

        // the employee only sees the items they are responsible for
        Assert.Equal(mine.Id, Assert.Single(ListOf(await MakeController(db, mine.ResponsibleUserId).GetAll())).Id);
        // the manager only sees their department
        Assert.Equal(mine.Id, Assert.Single(ListOf(await MakeController(db, manager.Id).GetAll())).Id);
        // finance only sees items with a cost
        Assert.Equal(other.Id, Assert.Single(ListOf(await MakeController(db, finance.Id).GetAll())).Id);
        // the admin sees everything, the one that expires first comes first
        var all = ListOf(await MakeController(db, admin.Id).GetAll());
        Assert.Equal(new[] { mine.Id, other.Id }, all.Select(i => i.Id));
    }

    public async Task Create_EmployeeWithValidData_Created()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Active, 100);
        var controller = MakeController(db, item.ResponsibleUserId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var result = await controller.Create(new CreateItemRequest
        {
            Name = "Zoom",
            CategoryId = item.CategoryId,
            StartDate = today,
            ExpirationDate = today.AddYears(1),
            Cost = 120,
        });

        var created = Assert.IsType<CreatedResult>(result);
        var response = Assert.IsType<ItemResponse>(created.Value);
        Assert.Equal("Zoom", response.Name);
        Assert.Equal(item.ResponsibleUserId, response.ResponsibleUserId);
    }

    [Fact]
    public async Task Create_ExpirationInThePast_BadRequest()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Active, 100);
        var controller = MakeController(db, item.ResponsibleUserId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var result = await controller.Create(new CreateItemRequest
        {
            Name = "Zoom",
            CategoryId = item.CategoryId,
            StartDate = today.AddYears(-2),
            ExpirationDate = today.AddDays(-1),
        });

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("The expiration date must be a future date.", bad.Value);
    }

    [Fact]
    public async Task Update_ResponsibleEmployee_Ok()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Active, 100);

        var result = await MakeController(db, item.ResponsibleUserId).Update(item.Id, new UpdateItemRequest { Name = "Renamed" });

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal("Renamed", Assert.IsType<ItemResponse>(ok.Value).Name);
    }

    [Fact]
    public async Task Update_ExpiredItem_BadRequest()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Expired, -5);

        var result = await MakeController(db, item.ResponsibleUserId).Update(item.Id, new UpdateItemRequest { Name = "Renamed" });

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Update_OtherEmployeesItem_NotFound()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Active, 100);
        var other = TestData.AddItem(db, LifecycleState.Active, 100);

        var result = await MakeController(db, other.ResponsibleUserId).Update(item.Id, new UpdateItemRequest { Name = "Renamed" });

        Assert.IsType<NotFoundResult>(result);
    }


    [Fact]
    public async Task Reassign_ManagerToAnotherEmployee_Ok()
    {
        using var db = TestData.CreateDb();
        var manager = new User { FirstName = "Maria", LastName = "Manager", Email = "maria@test.com", RoleId = 3 };
        var item = TestData.AddItem(db, LifecycleState.Active, 100, manager: manager);
        var newEmployee = TestData.AddUser(db, roleId: 2, departmentId: item.DepartmentId);

        var result = await MakeController(db, manager.Id).Reassign(item.Id, new ReassignItemRequest { ResponsibleUserId = newEmployee.Id });

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(newEmployee.Id, Assert.IsType<ItemResponse>(ok.Value).ResponsibleUserId);
    }

    [Fact]
    public async Task Reassign_UnknownEmployee_BadRequest()
    {
        using var db = TestData.CreateDb();
        var manager = new User { FirstName = "Maria", LastName = "Manager", Email = "maria@test.com", RoleId = 3 };
        var item = TestData.AddItem(db, LifecycleState.Active, 100, manager: manager);

        var result = await MakeController(db, manager.Id).Reassign(item.Id, new ReassignItemRequest { ResponsibleUserId = 999 });

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Reassign_ItemOfAnotherDepartment_NotFound()
    {
        using var db = TestData.CreateDb();
        var manager = new User { FirstName = "Maria", LastName = "Manager", Email = "maria@test.com", RoleId = 3 };
        TestData.AddItem(db, LifecycleState.Active, 100, manager: manager);
        var other = TestData.AddItem(db, LifecycleState.Active, 100);

        var result = await MakeController(db, manager.Id).Reassign(other.Id, new ReassignItemRequest { ResponsibleUserId = other.ResponsibleUserId });

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Cancel_ManagerActiveItem_Ok()
    {
        using var db = TestData.CreateDb();
        var manager = new User { FirstName = "Maria", LastName = "Manager", Email = "maria@test.com", RoleId = 3 };
        var item = TestData.AddItem(db, LifecycleState.Active, 100, manager: manager);

        var result = await MakeController(db, manager.Id).Cancel(item.Id);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(LifecycleState.Cancelled, Assert.IsType<ItemResponse>(ok.Value).LifecycleState);
    }

    [Fact]
    public async Task Cancel_WithOpenRequest_BadRequest()
    {
        using var db = TestData.CreateDb();
        var manager = new User { FirstName = "Maria", LastName = "Manager", Email = "maria@test.com", RoleId = 3 };
        var item = TestData.AddItem(db, LifecycleState.ExpiringSoon, 10, manager: manager);
        TestData.AddRequest(db, item, RequestStatus.PendingManagerApproval);

        var result = await MakeController(db, manager.Id).Cancel(item.Id);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("You cannot cancel the item because it has a renewal request open.", bad.Value);
    }

    [Fact]
    public async Task Cancel_MissingItem_NotFound()
    {
        using var db = TestData.CreateDb();
        var manager = TestData.AddUser(db, roleId: 3);

        var result = await MakeController(db, manager.Id).Cancel(999);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task GetPeriods_ReturnsThePeriodsInOrder()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Active, 100);

        var result = await MakeController(db, item.ResponsibleUserId).GetPeriods(item.Id);

        var ok = Assert.IsType<OkObjectResult>(result);
        var periods = Assert.IsType<List<PeriodResponse>>(ok.Value);
        Assert.Equal(1, Assert.Single(periods).PeriodNumber);
    }

    [Fact]
    public async Task GetPeriods_OtherEmployee_NotFound()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.Active, 100);
        var other = TestData.AddItem(db, LifecycleState.Active, 100);

        var result = await MakeController(db, other.ResponsibleUserId).GetPeriods(item.Id);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task GetHistory_ReturnsTheStateChanges()
    {
        using var db = TestData.CreateDb();
        var item = TestData.AddItem(db, LifecycleState.ExpiringSoon, 10);
        db.ItemStateHistory.Add(new ItemStateHistory
        {
            ItemId = item.Id,
            FromState = LifecycleState.Active,
            ToState = LifecycleState.ExpiringSoon,
            ChangedAt = DateTime.UtcNow,
            ChangedByUserId = item.ResponsibleUserId,
        });
        db.SaveChanges();

        var result = await MakeController(db, item.ResponsibleUserId).GetHistory(item.Id);

        var ok = Assert.IsType<OkObjectResult>(result);
        var history = Assert.IsType<List<StateHistoryResponse>>(ok.Value);
        Assert.Single(history);
    }

    [Fact]
    public async Task GetHistory_MissingItem_NotFound()
    {
        using var db = TestData.CreateDb();
        var admin = TestData.AddUser(db, roleId: 1);

        var result = await MakeController(db, admin.Id).GetHistory(999);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Import_NoFile_BadRequest()
    {
        using var db = TestData.CreateDb();
        var manager = TestData.AddUser(db, roleId: 3);

        var result = await MakeController(db, manager.Id).Import(null!);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Import_FileBiggerThan2MB_BadRequest()
    {
        using var db = TestData.CreateDb();
        var manager = TestData.AddUser(db, roleId: 3);
        var big = new FormFile(new MemoryStream(), 0, 3 * 1024 * 1024, "file", "items.xlsx");

        var result = await MakeController(db, manager.Id).Import(big);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Import_NotAnExcelFile_BadRequest()
    {
        using var db = TestData.CreateDb();
        var manager = TestData.AddUser(db, roleId: 3);
        var bytes = Encoding.ASCII.GetBytes("name,category");
        var csv = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "items.csv");

        var result = await MakeController(db, manager.Id).Import(csv);

        Assert.IsType<BadRequestObjectResult>(result);
    }
}