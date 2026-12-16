using Microsoft.Extensions.Logging;

namespace Aspire.Hosting.Minecraft.Worker.Services;

/// <summary>
/// Manages text_display entities on the 3rd-floor console wall of Grand Watchtower buildings.
/// Each watchtower gets a floating display showing the last 8 log entries for that resource,
/// color-coded by severity (red=Error/Critical, yellow=Warning, white=Info).
/// Updated every worker cycle via /data merge entity RCON commands.
/// </summary>
internal sealed class TextDisplayConsoleService(
    RconService rcon,
    StructureBuilder structures,
    LogBufferService logBuffer,
    AspireResourceMonitor monitor,
    ILogger<TextDisplayConsoleService> logger)
{
    private readonly HashSet<string> _initializedConsoles = new(StringComparer.OrdinalIgnoreCase);

    // Minecraft color codes
    private const string ColorAqua = "§b";
    private const string ColorBold = "§l";
    private const string ColorReset = "§r";
    private const string ColorRed = "§c";
    private const string ColorYellow = "§e";
    private const string ColorWhite = "§f";
    private const string ColorGray = "§7";

    /// <summary>
    /// Places initial console text_display entities for all resources that have a console position.
    /// Call once after the village is built.
    /// </summary>
    public async Task InitializeConsolesAsync(CancellationToken ct)
    {
        foreach (var resource in monitor.Resources.Values)
        {
            if (!structures.TryGetConsolePosition(resource.Name, out var pos))
                continue;

            await PlaceConsoleAsync(resource.Name, pos, ct);
        }
    }

    /// <summary>
    /// Refreshes console text for all initialized consoles.
    /// Call every worker update cycle.
    /// </summary>
    public async Task UpdateConsolesAsync(CancellationToken ct)
    {
        foreach (var resource in monitor.Resources.Values)
        {
            if (!structures.TryGetConsolePosition(resource.Name, out var pos))
                continue;

            // Place on first encounter if not yet initialized
            if (!_initializedConsoles.Contains(resource.Name))
            {
                await PlaceConsoleAsync(resource.Name, pos, ct);
                continue;
            }

            await RefreshConsoleTextAsync(resource.Name, pos, ct);
        }
    }

    private async Task PlaceConsoleAsync(string resourceName, (int X, int Y, int Z) pos, CancellationToken ct)
    {
        try
        {
            // Kill any existing console entities for this resource to avoid duplicates
            var tag = ConsoleTag(resourceName);
            await rcon.SendCommandAsync($"kill @e[tag={tag}]", ct);

            var text = BuildConsoleText(resourceName);

            // Summon a text_display entity: billboard center (always faces viewer), dark background,
            // wide line width to fit log messages without wrapping, no shadow for clarity.
            var cmd = $"summon minecraft:text_display {pos.X} {pos.Y} {pos.Z} " +
                      $"{{Tags:[\"{tag}\"]," +
                      $"text:'{{\"text\":\"{EscapeJson(text)}\"}}'" +
                      $",background:1090519040" +  // 0x41000000 — dark semi-transparent black
                      $",line_width:300" +
                      $",see_through:0b" +
                      $",billboard:\"center\"" +
                      $",scale:[1.0f,1.0f,1.0f]}}";

            await rcon.SendCommandAsync(cmd, ct);
            _initializedConsoles.Add(resourceName);

            logger.LogDebug("Console placed for {Resource} at ({X},{Y},{Z})", resourceName, pos.X, pos.Y, pos.Z);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to place console for {Resource}", resourceName);
        }
    }

    private async Task RefreshConsoleTextAsync(string resourceName, (int X, int Y, int Z) pos, CancellationToken ct)
    {
        try
        {
            var tag = ConsoleTag(resourceName);
            var text = BuildConsoleText(resourceName);

            // Update text in-place without kill/resummon — no flicker
            var cmd = $"data merge entity @e[tag={tag},limit=1] " +
                      $"{{text:'{{\"text\":\"{EscapeJson(text)}\"}}'}}";

            await rcon.SendCommandAsync(cmd, ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to refresh console text for {Resource}", resourceName);
        }
    }

    private string BuildConsoleText(string resourceName)
    {
        var entries = logBuffer.GetRecent(resourceName, count: 8);

        var lines = new System.Text.StringBuilder();

        // Header: resource name in aqua bold
        lines.Append($"{ColorAqua}{ColorBold}=== {resourceName} ==={ColorReset}");

        if (entries.Count == 0)
        {
            lines.Append($"\n{ColorGray}  No log entries yet.");
        }
        else
        {
            foreach (var entry in entries)
            {
                var color = entry.Severity.ToUpperInvariant() switch
                {
                    "ERROR" or "CRITICAL" or "FATAL" => ColorRed,
                    "WARNING" or "WARN" => ColorYellow,
                    _ => ColorWhite
                };

                var time = entry.Timestamp.ToString("HH:mm:ss");
                var severity = entry.Severity.Length >= 4 ? entry.Severity[..4].ToUpper() : entry.Severity.ToUpper();

                // Truncate long messages to keep the display tidy
                var message = entry.Message.Length > 60
                    ? entry.Message[..57] + "..."
                    : entry.Message;

                lines.Append($"\n{color}[{time}] {severity} {ColorReset}{message}");
            }
        }

        return lines.ToString();
    }

    private static string ConsoleTag(string resourceName)
        => $"log_console_{resourceName.ToLowerInvariant().Replace("-", "_")}";

    private static string EscapeJson(string text)
        => text
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\n", "\\n")
            .Replace("\r", "");
}
