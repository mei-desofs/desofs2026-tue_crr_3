using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using TeaShop.Domain.Catalog;
using TeaShop.Domain.Exceptions;
using TeaShop.Domain.Users;
using TeaShop.Infrastructure.Persistence.Repositories.Interfaces;
using TeaShop.Infrastructure.Security.Interfaces;
using TeaShop.IntegrationTests;
using Xunit;

namespace TeaShop.Test.Integration;

public class CatalogTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;

    public ITeaRepository _teaRepositoryMock { get; } = Substitute.For<ITeaRepository>();
    public IFileUploadService _fileUploadServiceMock { get; } = Substitute.For<IFileUploadService>();

    public CatalogTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging =>
            {
                logging.AddConsole();
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITeaRepository>();
                services.AddSingleton(_teaRepositoryMock);

                services.RemoveAll<IFileUploadService>();
                services.AddSingleton(_fileUploadServiceMock);
            });
        }).CreateClient();
    }

    private void AuthenticateAsManager()
    {
        var adminSession = CustomWebApplicationFactory.CreateMockSession(Guid.NewGuid(), Roles.Admin);

        _factory.SessionRepositoryMock
            .FindByTokenAsync("admin-token", Arg.Any<CancellationToken>())
            .Returns(adminSession.Session);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "admin-token");
    }

    [Fact]
    public async Task GetAll_ShouldReturn200_AndList()
    {
        var mockTeas = new List<Tea> { Tea.Create("Oolong", 10.0m, 5, Guid.NewGuid()) };
        _teaRepositoryMock.GetAllAsync(Arg.Any<CancellationToken>()).Returns(mockTeas);

        var response = await _client.GetAsync("/api/catalog");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetById_Invalid_ShouldReturn404()
    {
        var targetId = Guid.NewGuid();
        _teaRepositoryMock.GetByIdAsync(targetId, Arg.Any<CancellationToken>())
            .Returns((Tea?)null);

        var response = await _client.GetAsync($"/api/catalog/{targetId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Create_WithoutAuthentication_ShouldReturn401()
    {
        var request = new { name = "Green Tea", price = 10, stock = 5, categoryId = Guid.NewGuid() };
        using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/catalog", content);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Update_WithoutAuthentication_ShouldReturn401()
    {
        var request = new { name = "Updated Tea", price = 12, stock = 8, categoryId = Guid.NewGuid() };
        using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

        var response = await _client.PutAsync($"/api/catalog/{Guid.NewGuid()}", content);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Delete_WithoutAuthentication_ShouldReturn401()
    {
        var response = await _client.DeleteAsync($"/api/catalog/{Guid.NewGuid()}");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Create_AsManager_ShouldReturn201Created()
    {
        AuthenticateAsManager();
        var request = new { name = "Oolong Tea", price = 15.0m, stock = 20, categoryId = Guid.NewGuid() };
        using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/catalog", content);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Update_AsManager_WithValidId_ShouldReturn200Ok()
    {
        AuthenticateAsManager();
        var teaId = Guid.NewGuid();
        var tea = Tea.Create("Oolong", 15.0m, 20, Guid.NewGuid());

        _teaRepositoryMock.GetByIdAsync(teaId, Arg.Any<CancellationToken>())
            .Returns(tea);

        var request = new { name = "Matcha", price = 25.0m, stock = 10, categoryId = Guid.NewGuid() };
        using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

        var response = await _client.PutAsync($"/api/catalog/{teaId}", content);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Update_AsManager_WithNonExistentId_ShouldReturn404NotFound()
    {
        AuthenticateAsManager();
        var nonExistentId = Guid.NewGuid();

        _teaRepositoryMock.GetByIdAsync(nonExistentId, Arg.Any<CancellationToken>())
            .Returns((Tea?)null);

        var request = new { name = "Matcha", price = 25.0m, stock = 10, categoryId = Guid.NewGuid() };
        using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

        var response = await _client.PutAsync($"/api/catalog/{nonExistentId}", content);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_AsManager_WithValidId_ShouldReturn204NoContent()
    {
        AuthenticateAsManager();
        var teaId = Guid.NewGuid();
        var tea = Tea.Create("Oolong", 15.0m, 20, Guid.NewGuid());

        _teaRepositoryMock.GetByIdAsync(teaId, Arg.Any<CancellationToken>())
            .Returns(tea);

        var response = await _client.DeleteAsync($"/api/catalog/{teaId}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Delete_AsManager_WithNonExistentId_ShouldReturn404NotFound()
    {
        AuthenticateAsManager();
        var nonExistentId = Guid.NewGuid();

        _teaRepositoryMock.GetByIdAsync(nonExistentId, Arg.Any<CancellationToken>())
            .Returns((Tea?)null);

        var response = await _client.DeleteAsync($"/api/catalog/{nonExistentId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UploadImage_AsManager_ShouldReturn200Ok()
    {
        AuthenticateAsManager();
        var teaId = Guid.NewGuid();
        var tea = Tea.Create("Oolong", 15.0m, 20, Guid.NewGuid());

        _teaRepositoryMock.GetByIdWithImagesAsync(teaId, Arg.Any<CancellationToken>())
            .Returns(tea);

        _fileUploadServiceMock.SaveFileAsync(Arg.Any<IFormFile>(), Arg.Any<CancellationToken>())
            .Returns("secure/path/to/image.png");

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "File", "test.png");

        var response = await _client.PostAsync($"/api/catalog/{teaId}/image", form);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task UploadImage_AsManager_WithNonExistentId_ShouldReturn404NotFound()
    {
        AuthenticateAsManager();
        var nonExistentId = Guid.NewGuid();

        _teaRepositoryMock.GetByIdWithImagesAsync(nonExistentId, Arg.Any<CancellationToken>())
            .Returns((Tea?)null);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 137, 80, 78, 71 });
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "File", "test.png");

        var response = await _client.PostAsync($"/api/catalog/{nonExistentId}/image", form);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UploadImage_AsManager_WithInvalidFile_ShouldReturn400BadRequest_OnDomainException()
    {
        AuthenticateAsManager();
        var teaId = Guid.NewGuid();
        var tea = Tea.Create("Oolong", 15.0m, 20, Guid.NewGuid());

        _teaRepositoryMock.GetByIdWithImagesAsync(teaId, Arg.Any<CancellationToken>())
            .Returns(tea);

        _fileUploadServiceMock.SaveFileAsync(Arg.Any<IFormFile>(), Arg.Any<CancellationToken>())
            .Throws(new DomainException("Invalid image file format."));

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0, 0, 0, 0 });
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "File", "invalid.txt");

        var response = await _client.PostAsync($"/api/catalog/{teaId}/image", form);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetImage_WhenFileIsMissingFromServer_ShouldReturn404NotFound_WithErrorMessage()
    {
        var teaId = Guid.NewGuid();
        var tea = Tea.Create("Oolong", 15.0m, 20, Guid.NewGuid());
        tea.SetImage("test.png", "uploads/test.png", 1024);

        _teaRepositoryMock.GetByIdWithImagesAsync(teaId, Arg.Any<CancellationToken>())
            .Returns(tea);

        _fileUploadServiceMock.ReadFileAsync("uploads/test.png", Arg.Any<CancellationToken>())
            .Throws(new FileNotFoundException());

        var response = await _client.GetAsync($"/api/catalog/{teaId}/image");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("Image file is missing from server.");
    }

    [Fact]
    public async Task DeleteImage_AsManager_WithValidId_ShouldReturn204NoContent()
    {
        AuthenticateAsManager();
        var teaId = Guid.NewGuid();
        var tea = Tea.Create("Oolong", 15.0m, 20, Guid.NewGuid());
        tea.SetImage("test.png", "uploads/test.png", 1024);

        _teaRepositoryMock.GetByIdWithImagesAsync(teaId, Arg.Any<CancellationToken>())
            .Returns(tea);

        var response = await _client.DeleteAsync($"/api/catalog/{teaId}/image");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DeleteImage_AsManager_WithNonExistentId_ShouldReturn404NotFound()
    {
        AuthenticateAsManager();
        var nonExistentId = Guid.NewGuid();

        _teaRepositoryMock.GetByIdWithImagesAsync(nonExistentId, Arg.Any<CancellationToken>())
            .Returns((Tea?)null);

        var response = await _client.DeleteAsync($"/api/catalog/{nonExistentId}/image");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}