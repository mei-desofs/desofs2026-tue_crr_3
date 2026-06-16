using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions; // Crucial for throwing specific exceptions
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using TeaShop.Application.Orders.DTOs;
using TeaShop.Domain.Catalog;
using TeaShop.Domain.Exceptions;
using TeaShop.Domain.Orders;
using TeaShop.Domain.Users;
using TeaShop.Infrastructure.Persistence.Repositories.Interfaces;
using TeaShop.IntegrationTests;
using Xunit;

namespace TeaShop.Test.Integration;

public class OrderControllerCoverageTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;

    public IOrderRepository OrderRepositoryMock { get; } = Substitute.For<IOrderRepository>();
    public ITeaRepository TeaRepositoryMock { get; } = Substitute.For<ITeaRepository>();
    public IUnitOfWork UnitOfWorkMock { get; } = Substitute.For<IUnitOfWork>();

    public OrderControllerCoverageTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOrderRepository>();
                services.AddSingleton(OrderRepositoryMock);

                services.RemoveAll<ITeaRepository>();
                services.AddSingleton(TeaRepositoryMock);

                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton(UnitOfWorkMock);
            });
        }).CreateClient();
    }

    private void AuthenticateClient(string claimUserId, string role, string token)
    {
        Guid.TryParse(claimUserId, out var parsedGuid);
        var userSession = CustomWebApplicationFactory.CreateMockSession(parsedGuid, role);

        _factory.SessionRepositoryMock
            .FindByTokenAsync(token, Arg.Any<CancellationToken>())
            .Returns(userSession.Session);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }



    [Theory]
    [InlineData("/api/orders", "POST")]
    [InlineData("/api/orders/me", "GET")]
    [InlineData("/api/orders/00000000-0000-0000-0000-000000000000/cancel", "PATCH")] // valid structural string format
    public async Task Endpoints_WithMalformedOrMissingUserClaim_ShouldReturn401Unauthorized(string url, string method)
    {
        _client.DefaultRequestHeaders.Authorization = null;

        HttpResponseMessage response;

        if (method == "POST")
        {
            var request = new CreateOrderRequest(new List<CreateOrderItemRequest> { new(Guid.NewGuid(), 1) });
            response = await _client.PostAsJsonAsync(url, request);
        }
        else if (method == "PATCH")
        {
            response = await _client.PatchAsync(url, null);
        }
        else
        {
            response = await _client.GetAsync(url);
        }

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }


    [Fact]
    public async Task CreateOrder_Success_ShouldReturn201CreatedAndHitCreatedAtAction()
    {
        var userId = Guid.NewGuid();
        AuthenticateClient(userId.ToString(), Roles.Customer, "valid-user-create");

        var realTea = Tea.Create("Matcha Green Tea", 5.00m, stock: 10, categoryId: Guid.NewGuid());
        var assignedTeaId = realTea.Id; 

        var request = new CreateOrderRequest(new List<CreateOrderItemRequest>
    {
        new(assignedTeaId, 1)
    });

        TeaRepositoryMock.GetByIdAsync(assignedTeaId, Arg.Any<CancellationToken>())
            .Returns(realTea);

        var response = await _client.PostAsJsonAsync("/api/orders", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateOrder_CatchArgumentException_ShouldReturn400BadRequest()
    {
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Customer, "user-create-arg-ex");

        var request = new CreateOrderRequest(new List<CreateOrderItemRequest>());

        var response = await _client.PostAsJsonAsync("/api/orders", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateOrder_CatchKeyNotFoundException_ShouldReturn404NotFound()
    {
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Customer, "user-create-key-ex");
        var teaId = Guid.NewGuid();
        var request = new CreateOrderRequest(new List<CreateOrderItemRequest> { new(teaId, 1) });

        TeaRepositoryMock.GetByIdAsync(teaId, Arg.Any<CancellationToken>()).Returns((Tea?)null);

        var response = await _client.PostAsJsonAsync("/api/orders", request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }


    [Fact]
    public async Task CancelOrder_CatchKeyNotFoundException_ShouldReturn404NotFound()
    {
        var orderId = Guid.NewGuid();
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Customer, "user-cancel-not-found");

        OrderRepositoryMock.GetByIdAsync(orderId, Arg.Any<CancellationToken>()).Returns((Order)null!);

        var response = await _client.PatchAsync($"/api/orders/{orderId}/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }


    [Fact]
    public async Task UpdateOrderStatus_CatchArgumentException_ShouldReturn400BadRequest()
    {
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Admin, "admin-status-arg-ex");
        var orderId = Guid.NewGuid();
        var request = new UpdateOrderStatusRequest("NonExistentStatusEnumString");

        var response = await _client.PutAsJsonAsync($"/api/orders/{orderId}/status", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateOrderStatus_CatchKeyNotFoundException_ShouldReturn404NotFound()
    {
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Admin, "admin-status-key-ex");
        var orderId = Guid.NewGuid();
        var request = new UpdateOrderStatusRequest("Completed");

        OrderRepositoryMock.GetByIdAsync(orderId, Arg.Any<CancellationToken>()).Returns((Order)null!);

        var response = await _client.PutAsJsonAsync($"/api/orders/{orderId}/status", request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateOrderStatus_CatchDomainException_ShouldReturn400BadRequest()
    {
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Admin, "admin-status-domain-ex");
        var orderId = Guid.NewGuid();
        var request = new UpdateOrderStatusRequest("Completed");
        var teaId = Guid.NewGuid();

        var orderItem = OrderItem.Create(teaId, 2, 15.50m);
        var mockOrder = Order.Create(orderId, [orderItem]);

        OrderRepositoryMock.GetByIdAsync(orderId, Arg.Any<CancellationToken>()).Returns(mockOrder);

        OrderRepositoryMock.UpdateAsync(Arg.Any<Order>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainException("State transition is invalid."));

        var response = await _client.PutAsJsonAsync($"/api/orders/{orderId}/status", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }



    [Fact]
    public async Task ExportSalesReport_CatchArgumentException_ShouldReturn400BadRequest()
    {
        AuthenticateClient(Guid.NewGuid().ToString(), Roles.Admin, "admin-export-arg-ex");

        var request = new ExportSalesReportRequest("Q1 Report", DateTime.UtcNow.AddDays(5), DateTime.UtcNow);

        var response = await _client.PostAsJsonAsync("/api/orders/export", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }



    [Fact]
    public async Task Export_WithoutAuthentication_ShouldReturn401()
    {
        var request = new ExportSalesReportRequest(
            "Security_Test",
            DateTime.UtcNow.AddDays(-7),
            DateTime.UtcNow);

        using var content = new StringContent(
            JsonSerializer.Serialize(request),
            Encoding.UTF8,
            "application/json");

        var response = await _client.PostAsync("/api/orders/export", content);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Export_AsStandardUser_ShouldReturn403Forbidden()
    {
        var request = new ExportSalesReportRequest(
            "Security_Test",
            DateTime.UtcNow.AddDays(-7),
            DateTime.UtcNow);

        using var content = new StringContent(
            JsonSerializer.Serialize(request),
            Encoding.UTF8,
            "application/json");


        var userSession = CustomWebApplicationFactory.CreateMockSession(Guid.NewGuid(), Roles.Customer);

        _factory.SessionRepositoryMock
            .FindByTokenAsync("user-token", Arg.Any<CancellationToken>())
            .Returns(userSession.Session);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "user-token");

        var response = await _client.PostAsync("/api/orders/export", content);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }


    [Fact]
    public async Task Export_AsAdmin_WithValidRequest_ShouldReturn200AndFileDownload()
    {
        var request = new ExportSalesReportRequest(
            "Sales Report Q1",
            DateTime.UtcNow.AddDays(-7),
            DateTime.UtcNow);

        using var content = new StringContent(
            JsonSerializer.Serialize(request),
            Encoding.UTF8,
            "application/json");



        var orderUserId = Guid.NewGuid();
        var teaId = Guid.NewGuid();

        var orderItem = OrderItem.Create(teaId, 2, 15.50m);
        var mockOrder = Order.Create(orderUserId, [orderItem]);

        var ordersInDatabase = new List<Order> { mockOrder };

        OrderRepositoryMock.GetOrdersInDateRangeAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(ordersInDatabase);



        var adminSession = CustomWebApplicationFactory.CreateMockSession(Guid.NewGuid(), Roles.Admin);

        _factory.SessionRepositoryMock
            .FindByTokenAsync("admin-token", Arg.Any<CancellationToken>())
            .Returns(adminSession.Session);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "admin-token");

        var response = await _client.PostAsync("/api/orders/export", content);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        response.Content.Headers.ContentType?.MediaType.Should().Be("text/csv");

        var contentDisposition = response.Content.Headers.ContentDisposition;
        contentDisposition.Should().NotBeNull();
        contentDisposition!.DispositionType.Should().Be("attachment");
        contentDisposition.FileName.Should().Contain("Sales Report Q1_");
        contentDisposition.FileName.Should().EndWith(".csv");


        var fileBytes = await response.Content.ReadAsByteArrayAsync();
        var csvText = Encoding.UTF8.GetString(fileBytes);

        csvText.Should().Contain("OrderId,UserId,Status,CreatedAt,TotalAmount");
        csvText.Should().Contain(mockOrder.Id.ToString());
        csvText.Should().Contain(orderUserId.ToString());
        csvText.Should().Contain("Pending"); 
        csvText.Should().Contain("31.00");  
    }
}