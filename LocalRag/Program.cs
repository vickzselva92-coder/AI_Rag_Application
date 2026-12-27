using LocalRag.Components;
using LocalRag.Services;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var ollamaOptions = builder.Configuration.GetSection("Ollama").Get<OllamaOptions>() ?? new();
builder.Services.AddSingleton(ollamaOptions);
builder.Services.AddHttpClient<OllamaClient>(http =>
{
    http.BaseAddress = new Uri(ollamaOptions.BaseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromMinutes(10); // the first question is slow while the model loads
});
var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Add ConnectionStrings:Postgres to appsettings.json.");
var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
dataSourceBuilder.UseVector();
var dataSource = dataSourceBuilder.Build(); // keeps a pool of connections
builder.Services.AddSingleton(_ => dataSource);
builder.Services.AddSingleton<VectorStore>();
builder.Services.AddTransient<RagService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
