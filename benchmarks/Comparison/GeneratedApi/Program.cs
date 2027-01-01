using GeneratedApi;

await using WebApplication app = Api.Create(args);
await app.RunAsync();
