using System.Security.Claims;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ExampleApi.IntegrationTests.Infrastructure;

public class AuthenticatedOutputCachingTests
{
	[Theory]
	[InlineData("GET")]
	[InlineData("HEAD")]
	[InlineData("POST")]
	[InlineData("PUT")]
	[InlineData("PATCH")]
	[InlineData("DELETE")]
	public async Task AuthenticatedResponses_AreCachedAcrossUsersAndVaryByQuery(string method)
	{
		await using WebApplication app = await StartApp();
		string first = await Request(app, method, "alice", "?page=1");
		(await Request(app, method, "bob", "?page=1")).ShouldBe(first);
		(await Request(app, method, "alice", "?page=2")).ShouldNotBe(first);
	}

	[Fact]
	public async Task AnonymousResponses_AreCached()
	{
		await using WebApplication app = await StartApp();
		string first = await Request(app, "GET", null);
		(await Request(app, "GET", null)).ShouldBe(first);
	}

#if NET11_0_OR_GREATER
	[Fact]
	public async Task UserAuthenticatedDuringRequest_RetainsDefaultStorageRestriction()
	{
		await using WebApplication app = await StartApp("late-authentication");
		string first = await Request(app, "GET", null);
		(await Request(app, "GET", null)).ShouldNotBe(first);
	}
#endif

	[Theory]
	[InlineData("status")]
	[InlineData("cookie")]
	[InlineData("veto-before")]
	[InlineData("veto-after")]
	public async Task NonCacheableResponsesAndOtherPolicies_PreventStorage(string scenario)
	{
		await using WebApplication app = await StartApp(scenario);
		string first = await Request(app, "POST", "alice");
		(await Request(app, "POST", "alice")).ShouldNotBe(first);
	}

	[Theory]
	[InlineData("before")]
	[InlineData("after")]
	public async Task ExplicitQueryVariation_WorksInEitherOrder(string order)
	{
		await using WebApplication app = await StartApp("vary-" + order);
		string first = await Request(app, "POST", "alice", "?category=1&extra=a");
		(await Request(app, "POST", "alice", "?category=1&extra=b")).ShouldBe(first);
		(await Request(app, "POST", "alice", "?category=2&extra=a")).ShouldNotBe(first);
	}

	static async Task<string> Request(WebApplication app, string method, string? user, string query = "")
	{
		HttpContext response = await app.GetTestServer().SendAsync(context =>
		{
			if (user is not null)
			{
				context.User = new ClaimsPrincipal(new ClaimsIdentity(
					[new Claim(ClaimTypes.NameIdentifier, user)], "Test"));
				context.Request.Headers.Authorization = "Bearer test";
			}
			context.Request.Method = method;
			context.Request.Path = "/cache";
			context.Request.QueryString = new QueryString(query);
		}, TestContext.Current.CancellationToken);
		return response.Response.Headers["X-Invocation"].Single()!;
	}

	static async Task<WebApplication> StartApp(string? scenario = null)
	{
		WebApplicationBuilder builder = WebApplication.CreateBuilder();
		builder.WebHost.UseTestServer();
		builder.Services.AddOutputCache();
		WebApplication app = builder.Build();
		app.UseRouting();
		app.UseOutputCache();
		app.MapMethods("/cache", ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE"], (HttpContext context) =>
		{
			context.Response.Headers["X-Invocation"] = Guid.NewGuid().ToString();
			if (scenario == "status")
			{
				context.Response.StatusCode = StatusCodes.Status201Created;
			}
			if (scenario == "cookie")
			{
				context.Response.Cookies.Append("test", "value");
			}
			if (scenario == "late-authentication")
			{
				context.User = new ClaimsPrincipal(new ClaimsIdentity(
					[new Claim(ClaimTypes.NameIdentifier, "alice")], "Test"));
			}
			return Task.CompletedTask;
		}).CacheOutput(policy =>
		{
			if (scenario == "veto-before")
			{
				policy.AddPolicy<StorageVetoPolicy>();
			}
			if (scenario == "vary-before")
			{
				policy.SetVaryByQuery("category");
			}
			policy.AllowCachingAuthenticatedResponses();
			if (scenario == "veto-after")
			{
				policy.AddPolicy<StorageVetoPolicy>();
			}
			if (scenario == "vary-after")
			{
				policy.SetVaryByQuery("category");
			}
		});
		await app.StartAsync(TestContext.Current.CancellationToken);
		return app;
	}

	sealed class StorageVetoPolicy : IOutputCachePolicy
	{
		public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;
		public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;
		public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
		{
			context.AllowCacheStorage = false;
			return ValueTask.CompletedTask;
		}
	}
}
