using ExampleApi;
using ExampleApi.Data;
using ExampleApi.Infrastructure;
using IeuanWalker.MinimalApi.Endpoints;
using SharedFeature;

[assembly: IncludeEndpointsFrom<GetSharedFeatureEndpoint>]

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddValidation();
builder.AddApiVersioning();
builder.AddEndpoints();
builder.Services.AddSingleton<ITodoStore, InMemoryTodoStore>();
builder.Services.AddHttpContextAccessor();

WebApplication app = builder.Build();
app.UseHttpsRedirection();
app.UseExceptionHandler();
app.UseApiVersioning();
app.MapEndpoints();
app.UseScalar();

await app.RunAsync();
