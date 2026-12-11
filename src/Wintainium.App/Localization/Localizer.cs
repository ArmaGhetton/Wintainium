using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace Wintainium.App.Localization;

/// <summary>
/// Russian UI texts as data (<c>Localization/ru.json</c>), not as edits spread over the author's
/// files: updating from upstream then only has to re-check the dictionary, not re-merge a translation.
/// Exact strings are looked up first, then templates that keep <c>{0}</c>, <c>{1}</c> arguments.
/// </summary>
public static partial class Localizer
{
    private const string ResourceName = "Wintainium.App.Localization.ru.json";
    private const string CoreResourceName = "Wintainium.App.Localization.ru-core.json";

    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<Template> Templates = [];

    /// <summary>True once a dictionary was read; until then every text stays as the author wrote it.</summary>
    public static bool IsRussian { get; private set; }

    /// <summary>Reads <c>localization/ru.json</c> beside the exe when present, else the copy built into the exe.</summary>
    public static void Load()
    {
        if (IsRussian)
        {
            return;
        }

        try
        {
            // UI texts first, then the Core messages; an external file beside the exe wins
            LoadDictionary(ResourceName, "ru.json");
            LoadDictionary(CoreResourceName, "ru-core.json");
            IsRussian = Exact.Count > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // no dictionary: the app simply stays in English
        }
    }

    /// <summary>
    /// Reads <c>language</c> from wintainium-settings.json: "en" keeps the author's English UI,
    /// anything else (or no file) shows Russian. Unknown keys are kept by the app itself.
    /// </summary>
    public static void Configure(string? settingsFile)
    {
        if (settingsFile is null || !File.Exists(settingsFile))
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(settingsFile, Encoding.UTF8));
            foreach (JsonProperty pair in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(pair.Name, "language", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (pair.Value.ValueKind == JsonValueKind.String
                    && string.Equals(pair.Value.GetString(), "en", StringComparison.OrdinalIgnoreCase))
                {
                    Exact.Clear();
                    Templates.Clear();
                    IsRussian = false;
                }

                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // broken settings: keep the default (Russian)
        }
    }

    /// <summary>Translates one exact string, or fills a template; unknown text is returned unchanged.</summary>
    public static string T(string? text)
    {
        if (!IsRussian || string.IsNullOrEmpty(text))
        {
            return text ?? "";
        }

        if (Exact.TryGetValue(text, out string? exact))
        {
            return exact;
        }

        foreach (Template template in Templates)
        {
            Match match = template.Pattern.Match(text);
            if (match.Success)
            {
                return Substitute(template, match);
            }
        }

        // multi-line questions (e.g. the list of files a zip update kept): translate line by line,
        // after the whole-string templates above, so their own "\n" entries still win
        if (text.Contains('\n'))
        {
            string[] lines = text.Split('\n');
            bool named = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string translated = T(lines[i]);
                if (!string.Equals(translated, lines[i], StringComparison.Ordinal))
                {
                    lines[i] = translated;
                    named = true;
                }
            }

            if (named)
            {
                return string.Join("\n", lines);
            }
        }

        // log lines often indent a message that is translated on its own: "  No file was picked."
        if (text.Length > 0 && char.IsWhiteSpace(text[0]))
        {
            int at = text.Length - text.TrimStart().Length;
            string body = text[at..];
            if (body.Length > 0)
            {
                string translated = T(body);
                if (!string.Equals(translated, body, StringComparison.Ordinal))
                {
                    return string.Concat(text.AsSpan(0, at), translated);
                }
            }
        }

        // composed lines ("1 update available  -  4 apps  -  checked 09:05") translate part by part
        if (text.Contains("  -  ", StringComparison.Ordinal))
        {
            string[] parts = text.Split("  -  ");
            bool changed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string translated = T(parts[i]);
                if (!string.Equals(translated, parts[i], StringComparison.Ordinal))
                {
                    parts[i] = translated;
                    changed = true;
                }
            }

            if (changed)
            {
                return string.Join("  -  ", parts);
            }
        }

        // the --list table is built as one padded line: translate the known column values in place
        if (text.Contains("  ", StringComparison.Ordinal))
        {
            string inline = TranslateInline(text);
            if (!string.Equals(inline, text, StringComparison.Ordinal))
            {
                return inline;
            }
        }

        return text;
    }

    /// <summary>Translates one loaded control (text, header, button caption, tooltip, menu).</summary>
    public static void ApplyElement(DependencyObject? element)
    {
        if (!IsRussian || element is null)
        {
            return;
        }

        switch (element)
        {
            case TextBlock text when !BindingOperations.IsDataBound(text, TextBlock.TextProperty):
                text.Text = T(text.Text);
                break;
            case Window window:
                window.Title = T(window.Title);
                break;
            case HeaderedItemsControl items when items.Header is string header:
                items.Header = T(header);
                break;
            case HeaderedContentControl headered when headered.Header is string header:
                headered.Header = T(header);
                break;
            case ContentControl content when content.Content is string caption:
                content.Content = T(caption);
                break;
            case DataGrid grid:
                TranslateColumns(grid);
                break;
        }

        if (element is FrameworkElement fe)
        {
            if (fe.ToolTip is string tip)
            {
                fe.ToolTip = T(tip);
            }

            if (fe.ContextMenu is ContextMenu menu)
            {
                TranslateItems(menu.Items);
            }
        }
    }

    /// <summary>Walks a built window and translates everything visible in it.</summary>
    public static void ApplyTree(DependencyObject? root)
    {
        if (!IsRussian || root is null)
        {
            return;
        }

        Walk(root);

        static void Walk(DependencyObject node)
        {
            ApplyElement(node);
            if (node is not Visual and not System.Windows.Media.Media3D.Visual3D)
            {
                return;
            }

            int children = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < children; i++)
            {
                Walk(VisualTreeHelper.GetChild(node, i));
            }
        }
    }

    /// <summary>Loaded hook: a whole window at once, or a single control created later.</summary>
    public static void HandleLoaded(object? sender)
    {
        if (!IsRussian)
        {
            return;
        }

        if (sender is Window window)
        {
            ApplyTree(window);
        }
        else if (sender is DependencyObject element)
        {
            ApplyElement(element);
        }
    }

    private static void LoadDictionary(string resourceName, string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "localization", fileName);
        if (File.Exists(path))
        {
            Parse(File.ReadAllText(path, Encoding.UTF8));
            return;
        }

        using Stream? resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (resource is null)
        {
            return;
        }

        using var reader = new StreamReader(resource, Encoding.UTF8);
        Parse(reader.ReadToEnd());
    }

    private static void Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.TryGetProperty("strings", out JsonElement strings))
        {
            foreach (JsonProperty pair in strings.EnumerateObject())
            {
                Exact[pair.Name] = pair.Value.GetString() ?? pair.Name;
            }
        }

        if (root.TryGetProperty("templates", out JsonElement templates))
        {
            foreach (JsonElement item in templates.EnumerateArray())
            {
                string from = item.GetProperty("from").GetString() ?? "";
                string to = item.GetProperty("to").GetString() ?? "";
                if (from.Length > 0 && to.Length > 0)
                {
                    Templates.Add(Compile(from, to));
                }
            }
        }
    }

    private static Template Compile(string from, string to)
    {
        var pattern = new StringBuilder("^");
        var order = new List<int>();
        int at = 0;
        foreach (Match match in Placeholder().Matches(from))
        {
            pattern.Append(Regex.Escape(from[at..match.Index])).Append("(.*?)");
            order.Add(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
            at = match.Index + match.Length;
        }

        pattern.Append(Regex.Escape(from[at..])).Append('$');
        return new Template(
            new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.Singleline),
            to,
            [.. order]);
    }

    /// <summary>Column values that appear inside the padded table line printed by --list.</summary>
    private static readonly string[] InlineTerms =
    [
        "Update via", "check manually", "lookup failed", "token rejected",
        "rate limited", "site busy", "exe not found", "up to date",
        "zip install", "release page", "in-app", "installer", "download", "UPDATE",
        "Installed", "Released", "Latest", "Status", "App",
    ];

    private static string TranslateInline(string text)
    {
        string result = text;
        foreach (string term in InlineTerms)
        {
            if (!Exact.TryGetValue(term, out string? russian))
            {
                continue;
            }

            result = Regex.Replace(
                result,
                @"(?<![A-Za-z])" + Regex.Escape(term) + @"(?![A-Za-z])",
                russian,
                RegexOptions.CultureInvariant);
        }

        return result;
    }

    /// <summary>Values that are safe to translate inside a template argument (a status in a question).</summary>
    private static readonly HashSet<string> ArgumentTerms = new(StringComparer.Ordinal)
    {
        "UPDATE", "up to date", "token rejected", "rate limited", "site busy",
        "lookup failed", "exe not found", "check manually",
        "in-app", "installer", "zip install", "download", "release page", "EmuDeck",
    };

    private static string Substitute(Template template, Match match)
    {
        string result = template.Translation;
        for (int i = 0; i < template.Order.Length; i++)
        {
            string value = match.Groups[i + 1].Value;
            if (ArgumentTerms.Contains(value) && Exact.TryGetValue(value, out string? nested))
            {
                // an argument that is itself a known status or method, not an app name
                value = nested;
            }

            result = result.Replace(
                "{" + template.Order[i].ToString(CultureInfo.InvariantCulture) + "}",
                value,
                StringComparison.Ordinal);
        }

        return result;
    }

    private static void TranslateColumns(DataGrid grid)
    {
        foreach (DataGridColumn column in grid.Columns)
        {
            if (column.Header is string header)
            {
                column.Header = T(header);
            }
        }
    }

    private static void TranslateItems(ItemCollection items)
    {
        foreach (object? item in items)
        {
            if (item is MenuItem menu)
            {
                if (menu.Header is string header)
                {
                    menu.Header = T(header);
                }

                if (menu.ToolTip is string tip)
                {
                    menu.ToolTip = T(tip);
                }

                TranslateItems(menu.Items);
            }
        }
    }

    /// <summary>A dictionary entry with arguments, e.g. "{0} is running. Close it and try again."</summary>
    private sealed record Template(Regex Pattern, string Translation, int[] Order);

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Placeholder();
}
