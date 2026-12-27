using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.Services.FixMyPc;

internal sealed record FixFact(string Label, string Value);

/// <param name="Tone">Name of a tone of the StatusBadge template. The state always has its words too.</param>
internal sealed record FixEntry(string Title, string? State, string Tone, IReadOnlyList<string> Lines, IReadOnlyList<FixFact> Facts)
{
    public bool HasFacts => Facts.Count > 0;
}

/// <param name="Empty">What to say when there is no entry.</param>
internal sealed record FixSection(string Title, string? Empty, IReadOnlyList<FixEntry> Entries);

/// <summary>A <see cref="FixReport"/> in words. The history page shows it and both exports write it, so the three always say the same.</summary>
internal sealed record FixDocument(string Title, string Overall, string Tone, IReadOnlyList<FixFact> Facts, IReadOnlyList<FixFact> Counts, IReadOnlyList<FixSection> Sections, string Privacy)
{
    internal static FixDocument Create(FixReport report, CultureInfo culture)
    {
        string Say(string key, params object[] values) => FixMyPcText.Page("Report." + key, culture, values);
        var summary = FixSummary.Of(report);
        var overall = summary.Overall(report);
        var names = Names(report.Components);
        var items = report.Items.Where(item => item.Level != FixLevel.Unavailable).Select(item => (Item: item, Text: item.Recommendation)).ToArray();
        string Named(string title, string? component) => component is null ? title : $"{title} · {component}";
        string? Component(string target, string? name) => names.GetValueOrDefault(target) ?? (name is null ? null : PresentationText.Translate(name, culture));
        IReadOnlyList<FixFact> Facts(IEnumerable<FixReportValue> values) => [.. values.Select(value => value.Read()).Select(value => new FixFact(FixMyPcText.Label(value, culture), FixMyPcText.Value(value, culture)))];
        string Heading(FixReportItem item, FixRecommendation text) => Named(FixMyPcText.Title(text, culture), item.Personal ? null : Component(item.Target, item.Component));

        var hardware = report.Hardware.Where(result => result is { Told: false, State: not DiagnosticState.NotApplicable }).OrderBy(result => result.Category).Select(result =>
        {
            var verdict = FixReportResult.VerdictOf(result.Rule, result.Answer);
            return new FixEntry(Named($"{DiagnosisText.Name(result.Category, culture)}: {DiagnosisText.Title(result.Rule, culture)}", Component(result.Target, result.Component)),
                DiagnosisText.Name(result.State, culture), FixMyPcText.Tone(result.State, result.Severity),
                [DiagnosisText.Finding(result.Rule, verdict, culture), .. verdict.Physical ? [LocalizationService.Resources.GetString("Diagnosis.Physical", culture)!] : Array.Empty<string>()],
                [.. result.Severity == DiagnosticSeverity.None ? [] : new[] { new FixFact(Say("Severity"), DiagnosisText.Name(result.Severity, culture)) },
                 .. result.Confidence == DiagnosticConfidence.None ? [] : new[] { new FixFact(Say("Confidence"), DiagnosisText.Name(result.Confidence, culture)) }, .. Facts(result.Evidence)]);
        });
        var system = items.Where(item => item.Text.Hardware is null).Select(item => new FixEntry(Heading(item.Item, item.Text), FixMyPcText.Name(item.Item.Level, culture),
            FixMyPcText.Tone(item.Item.Level, item.Item.Severity), [.. new[] { FixMyPcText.Finding(item.Text, culture), FixMyPcText.Note(item.Text, report.UpdatesAt, culture), item.Item.Personal ? Say("Personal") : null }.OfType<string>()], Facts(item.Item.Evidence)));
        var advice = items.Where(item => FixMyPcText.Advice(item.Text, culture) is not null).Select(item => new FixEntry(Heading(item.Item, item.Text), FixMyPcText.Name(item.Item.Level, culture),
            FixMyPcText.Tone(item.Item.Level, item.Item.Severity), [FixMyPcText.Advice(item.Text, culture)!],
            item.Item.Actions.Count == 0 ? [] : [new(Say("Available"), string.Join("; ", item.Item.Actions.Select(id => FixActions.Find(id)).OfType<FixAction>().Select(action => FixMyPcText.Name(action, culture))))]));
        var steps = report.Steps.Where(step => FixActions.Find(step.Action) is not null).Select(step => new FixEntry(
            (step.Undo ? Say("Undone") + " " : "") + Named(FixMyPcText.Name(FixActions.Find(step.Action)!, culture), step.Name is null ? null : PresentationText.Translate(step.Name, culture)),
            FixMyPcText.Name(step.State, culture), FixMyPcText.Tone(step.State),
            [.. step.Reason == FixReason.None ? [] : new[] { FixMyPcText.Name(step.Reason, culture) }, .. FixMyPcText.Next(step.State, FixActions.Find(step.Action)!, step.Undo, culture) is { } next ? [next] : Array.Empty<string>()],
            [new(Say("Date"), step.At.ToLocalTime().ToString("g", culture)), new(Say("Duration"), FixMyPcText.Time(TimeSpan.FromSeconds(step.Seconds), culture)),
             .. Facts(step.Before).Select(fact => fact with { Label = $"{fact.Label} ({Say("Before")})" }), .. Facts(step.After).Select(fact => fact with { Label = $"{fact.Label} ({Say("After")})" })]));
        var unread = report.Sources.Where(source => source.State != ReadingState.Available).Select(source => FixMyPcText.Name(source.Kind, culture)).ToArray();
        string[] limits =
        [
            .. report.Items.Where(item => item.Level == FixLevel.Unavailable).Select(item => FixMyPcText.Finding(item.Recommendation, culture)),
            .. unread.Length == 0 ? [] : new[] { Say("Unread", string.Join(", ", unread)) },
            .. new[] { FixMyPcText.UpdatesNote(report.UpdatesAt, culture) }.OfType<string>(),
            .. items.Select(item => FixMyPcText.Limits(item.Text, culture)).OfType<string>(), Say("Limits"),
        ];

        return new(FixMyPcText.Title(culture) + " · WinCore Manager", FixMyPcText.Page("Overall." + overall, culture), summary.Tone(report),
            [new(Say("Version"), report.App), new(Say("Date"), report.At.ToLocalTime().ToString("g", culture)),
             .. report.HardwareAt is { } later ? new[] { new FixFact(Say("HardwareDate"), later.ToLocalTime().ToString("g", culture)) } : [], new(Say("Profile"), FixMyPcText.Kind(report, culture)),
             new(Say("Outcome"), FixMyPcText.Name(report.Outcome, culture)), new(Say("Duration"), FixMyPcText.Time(TimeSpan.FromSeconds(report.Seconds), culture))],
            [new(FixMyPcText.Page("Count.Confirmed", culture), summary.Confirmed.ToString(culture)), new(FixMyPcText.Page("Count.Attention", culture), summary.Attention.ToString(culture)),
             new(FixMyPcText.Page("Count.Improvements", culture), summary.Improvements.ToString(culture)), new(FixMyPcText.Page("Count.Normal", culture), summary.Normal.ToString(culture)),
             new(FixMyPcText.Page("Count.Unavailable", culture), summary.Unavailable.ToString(culture))],
            // With no component to list, the hardware section below already says it was not read.
            [.. report.Components.Count == 0 ? [] : new[] { new FixSection(Say("Components"), Say("NoHardware"), [.. report.Components.Select(part => new FixEntry($"{DiagnosisText.Name(part.Category, culture)}: {names[part.Id]}", null, "", [], Facts(part.Details)))]) },
             new(Say("Hardware"), Say("NoHardware"), [.. hardware]),
             .. report.HardwareOnly ? [] : new[] { new FixSection(Say("System"), Say("NoSystem"), [.. system]) },
             new(Say("Recommendations"), Say("NoRecommendations"), [.. advice]), new(Say("Steps"), Say("NoSteps"), [.. steps]),
             new(Say("Limitations"), null, [new("", null, "", [.. limits.Distinct()], [])])], Say("Privacy"));
    }

    /// <summary>The names on the screen. Two drives of the same model get a number, because their serial numbers never leave the reading.</summary>
    internal static IReadOnlyDictionary<string, string> Names(IReadOnlyList<FixReportComponent> components) => components.GroupBy(part => (part.Category, part.Name))
        .SelectMany(same => same.Select((part, index) => (part.Id, Name: same.Count() == 1 ? part.Name : $"{part.Name} ({index + 1})")))
        .GroupBy(part => part.Id).ToDictionary(same => same.Key, same => same.First().Name);

    internal string ToText()
    {
        var text = new StringBuilder().AppendLine(Title).AppendLine(new string('=', Title.Length)).AppendLine().AppendLine(Overall).AppendLine();
        foreach (var fact in Facts.Concat(Counts)) text.AppendLine($"{fact.Label}: {fact.Value}");
        foreach (var section in Sections)
        {
            text.AppendLine().AppendLine(section.Title).AppendLine(new string('-', section.Title.Length));
            if (section.Entries.Count == 0) text.AppendLine(section.Empty);
            foreach (var entry in section.Entries)
            {
                if (entry.Title.Length > 0) text.AppendLine((entry.State is null ? "" : $"[{entry.State}] ") + entry.Title);
                foreach (var line in entry.Lines) text.AppendLine("  " + line);
                foreach (var fact in entry.Facts) text.AppendLine($"  - {fact.Label}: {fact.Value}");
            }
        }
        return text.AppendLine().AppendLine(Privacy).ToString();
    }

    /// <summary>One file that opens without a network: the style and the image are inside it, and the policy of the page refuses everything else.</summary>
    internal string ToHtml(CultureInfo culture, byte[]? logo = null)
    {
        static string Safe(string? text) => WebUtility.HtmlEncode(text ?? "");
        static string List(IReadOnlyList<FixFact> facts) => facts.Count == 0 ? "" : $"<dl>{string.Concat(facts.Select(fact => $"<div><dt>{Safe(fact.Label)}</dt><dd>{Safe(fact.Value)}</dd></div>"))}</dl>";
        var html = new StringBuilder($"""
            <!doctype html>
            <html lang="{Safe(culture.Name)}">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{Safe(Title)}</title>
            <style>{Style}</style>
            </head>
            <body>
            <main>
            <header>{(logo is null ? "" : $"<img alt=\"\" src=\"data:image/png;base64,{Convert.ToBase64String(logo)}\">")}<div><h1>{Safe(Title)}</h1><p class="overall {Tone}">{Safe(Overall)}</p></div></header>
            {List(Facts)}
            <ul class="counts">{string.Concat(Counts.Select(count => $"<li><b>{Safe(count.Value)}</b>{Safe(count.Label)}</li>"))}</ul>

            """);
        foreach (var section in Sections)
        {
            html.AppendLine($"<section><h2>{Safe(section.Title)}</h2>");
            if (section.Entries.Count == 0) html.AppendLine($"<p>{Safe(section.Empty)}</p>");
            foreach (var entry in section.Entries)
                html.AppendLine($"<article>{(entry.Title.Length == 0 ? "" : $"<h3>{Safe(entry.Title)}{(entry.State is null ? "" : $" <span class=\"state {entry.Tone}\">{Safe(entry.State)}</span>")}</h3>")}" +
                    $"{string.Concat(entry.Lines.Select(line => $"<p>{Safe(line)}</p>"))}{List(entry.Facts)}</article>");
            html.AppendLine("</section>");
        }
        return html.AppendLine($"<footer>{Safe(Privacy)}</footer></main></body></html>").ToString();
    }

    /// <summary>The place and the kind of file are the choice of the person. Nothing is sent anywhere.</summary>
    internal void Export(string path, CultureInfo culture, byte[]? logo = null) => File.WriteAllText(path,
        Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase) ? ToText() : ToHtml(culture, logo), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    private const string Style = """
        :root{color-scheme:light dark;--back:#f4f6fb;--card:#fff;--text:#1b2333;--soft:#55607a;--line:#dbe1ec;--accent:#2563eb;--good:#0f7a43;--warn:#8a5300;--bad:#b3261e}
        @media (prefers-color-scheme:dark){:root{--back:#0f1420;--card:#171e2d;--text:#e8edf7;--soft:#a5b0c6;--line:#2b3549;--accent:#7fb0ff;--good:#5fd39a;--warn:#f0b95a;--bad:#ff9a92}}
        *{box-sizing:border-box}body{margin:0;background:var(--back);color:var(--text);font:15px/1.55 "Segoe UI",system-ui,sans-serif}main{max-width:920px;margin:0 auto;padding:32px 20px}
        header{display:flex;gap:18px;align-items:center;margin-bottom:18px}header img{width:72px;height:72px}h1{font-size:24px;margin:0}h2{font-size:18px;margin:34px 0 10px}h3{font-size:15px;margin:0 0 4px}
        p{margin:0 0 6px}.overall{font-size:17px;margin:4px 0 0}article{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:14px 16px;margin:0 0 10px;break-inside:avoid}
        dl{display:flex;flex-wrap:wrap;gap:4px 22px;margin:8px 0 0;font-size:13px}dl div{display:flex;gap:6px}dt{color:var(--soft)}dt:after{content:":"}dd{margin:0;overflow-wrap:anywhere}
        .counts{list-style:none;display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:10px;margin:18px 0 0;padding:0}.counts li{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:12px 14px;font-size:13px;color:var(--soft)}
        .counts b{display:block;font-size:24px;color:var(--text)}.state{display:inline-block;border:1px solid currentColor;border-radius:99px;padding:0 9px;font-size:12px;font-weight:600;color:var(--soft)}
        .Danger{color:var(--bad)}.Warning{color:var(--warn)}.Info{color:var(--accent)}.Success{color:var(--good)}footer{margin-top:30px;color:var(--soft);font-size:13px}
        """;
}
