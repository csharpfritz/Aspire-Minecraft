var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();

var app = builder.Build();

var isHealthy = true;
var errorWebhookUrl = app.Configuration["ASPIRE_MINECRAFT_ERROR_WEBHOOK"];
var logWebhookUrl = app.Configuration["ASPIRE_MINECRAFT_LOG_WEBHOOK"];

app.MapGet("/", () => isHealthy
    ? Results.Ok("Grand Village Demo API")
    : Results.Json(new { status = "unhealthy", message = "API service is not healthy" }, statusCode: 503));

app.MapGet("/health", () => isHealthy
    ? Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow })
    : Results.Json(new { status = "unhealthy", timestamp = DateTime.UtcNow }, statusCode: 503));

// Sends an Error-level log notification to the Minecraft worker.
// Error/Critical entries spawn a TNT minecart AND appear on the in-world console display.
app.MapPost("/trigger-error", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    logger.LogError("User-triggered error on API service — simulating application failure");

    var webhookUrl = logWebhookUrl ?? errorWebhookUrl;
    if (!string.IsNullOrEmpty(webhookUrl))
    {
        try
        {
            var client = httpClientFactory.CreateClient();
            await client.PostAsJsonAsync(webhookUrl,
                new { resourceName = "api", message = "User-triggered error: simulating application failure", severityText = "Error" });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send log webhook to {Url}", webhookUrl);
        }
    }

    return Results.Ok(new { message = "Error triggered — OTel error log emitted and error cart spawned" });
});

// Sends a Warning-level log notification to the Minecraft worker.
// Warnings appear on the in-world console display but do NOT spawn a minecart.
app.MapPost("/trigger-warning", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    logger.LogWarning("User-triggered warning on API service — high memory usage simulated");

    if (!string.IsNullOrEmpty(logWebhookUrl))
    {
        try
        {
            var client = httpClientFactory.CreateClient();
            await client.PostAsJsonAsync(logWebhookUrl,
                new { resourceName = "api", message = "High memory usage detected (simulated)", severityText = "Warning" });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send log webhook to {Url}", logWebhookUrl);
        }
    }

    return Results.Ok(new { message = "Warning triggered — visible on the in-world console display" });
});

app.Run();
