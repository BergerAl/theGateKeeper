using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.RegularExpressions;
using TheGateKeeper.Server.Authorization;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// Login by default: an endpoint is either on the public list or says who may use it.
/// </summary>
[TestClass]
public sealed class PublicEndpointsTests
{
    private static List<(string Method, string Path, RouteEndpoint Endpoint)> GetEndpoints(GateKeeperApiFactory factory) =>
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Cast<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } methods ? methods : [""])
                .Select(method => (method, "/" + e.RoutePattern.RawText!.Trim('/'), e)))
            .ToList();

    private static bool IsListed(string method, string path) =>
        PublicEndpoints.Routes.Contains(path) || PublicEndpoints.Routes.Contains($"{method} {path}");

    [TestMethod]
    [DataRow("Testing")]
    [DataRow("Development")]
    public void EveryEndpoint_IsOnThePublicListOrNamesItsPolicy(string environment)
    {
        using var factory = new GateKeeperApiFactory(environment);

        foreach (var (method, path, endpoint) in GetEndpoints(factory))
        {
            var isProtected = endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null;
            var isOpen = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;

            Assert.AreEqual(IsListed(method, path), isOpen, $"{method} {path}: only the public list may open an endpoint.");
            Assert.AreNotEqual(isOpen, isProtected, $"{method} {path}: add RequireAuthorization or an entry in PublicEndpoints, not both.");
        }
    }

    [TestMethod]
    public void PublicList_HasNoEntryWithoutAnEndpoint()
    {
        using var factory = new GateKeeperApiFactory("Development");
        var existing = GetEndpoints(factory).SelectMany(e => new[] { e.Path, $"{e.Method} {e.Path}" }).ToHashSet(StringComparer.OrdinalIgnoreCase);

        CollectionAssert.AreEqual(Array.Empty<string>(), PublicEndpoints.Routes.Where(r => !existing.Contains(r)).ToArray());
    }

    [TestMethod]
    public async Task EveryEndpoint_WithoutToken_AnswersOnlyWhenListed()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(token: null);

        // The full health check would call the Riot API.
        foreach (var (method, path, _) in GetEndpoints(factory).Where(e => e.Path != "/api/health"))
        {
            var address = Regex.Replace(path, @"\{[^}]*\}", "x");
            using var request = new HttpRequestMessage(new HttpMethod(method.Length > 0 ? method : "GET"), address);
            using var response = await client.SendAsync(request);

            Assert.AreEqual(!IsListed(method, path), response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path}: {response.StatusCode}");
        }
    }

    [TestMethod]
    [DataRow("/api/does-not-exist")]
    [DataRow("/openapi/v1.json")]
    public async Task UnknownAddress_WithoutToken_Returns401(string path)
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(token: null);

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }

    [TestMethod]
    public async Task StartPageCalls_WithForgedToken_StillAnswer()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.ForgedAdmin());

        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/api/TheGateKeeper/getHistory?userName=x")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/api/AppConfiguration/getGateKeeperInfo")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await client.PostAsync("/backendUpdate/negotiate?negotiateVersion=1", null)).StatusCode);
    }

    [TestMethod]
    public async Task Development_SwaggerAndPreflight_WorkWithoutToken()
    {
        using var factory = new GateKeeperApiFactory("Development");
        using var client = factory.CreateClient(token: null);

        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("/swagger/index.html")).StatusCode);

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/keycloak/users");
        preflight.Headers.Add("Origin", "http://localhost:3000");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");
        using var response = await client.SendAsync(preflight);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.AreEqual("http://localhost:3000", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}
