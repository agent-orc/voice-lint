#:project ../VoiceStudio.Api.csproj
#:property PublishAot=false

using VoiceStudio;

var failures = 0;
void Check(bool condition, string name)
{
    Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name}");
    if (!condition) failures++;
}

void MarkdownFences()
{
    foreach (var marker in new[] { "-", "1.", "12)" })
    {
        var indent = new string(' ', marker.Length + 1);
        var source = $"{marker} item\n\n{indent}  ```\n{indent}  powerful\n{indent}```\n\nPowerful.";
        var parsed = DocumentParser.Parse(source, "markdown");
        Check(parsed.Units.Select(u => u.Text).SequenceEqual(["item", "Powerful."]) &&
            DocumentParser.Analyze(parsed.Units) is [{ Quote: "Powerful" }] &&
            parsed.Html.Contains("powerful\n</code></pre>") &&
            parsed.Html.Contains("data-voice-unit=\"u-1\">Powerful."), $"MarkdownFences relative to {marker} item");
    }
    foreach (var inner in new[] { "```", "~~~", "````text", "    ````" })
    {
        var source = $"````md\r\n{inner}\r\npowerful code\r\n`````\r\nLeistungsstarke Suche.";
        var parsed = DocumentParser.Parse(source, "markdown");
        Check(parsed.Units.Select(u => u.Text).SequenceEqual(["Leistungsstarke Suche."]) &&
            DocumentParser.Analyze(parsed.Units) is [{ Quote: "Leistungsstarke" }] &&
            parsed.Html.Contains("powerful code\n</code></pre>") &&
            parsed.Html.Contains("data-voice-unit=\"u-0\">Leistungsstarke Suche."), $"MarkdownFences {inner}");
    }
}

void MarkdownLinks()
{
    const string prose = "See [draft] and [unfinished";
    var literal = DocumentParser.Parse(prose, "markdown");
    Check(literal.Html.Contains($">{prose}</span>"), "MarkdownLinks preserves literal opening brackets in preview");

    foreach (var title in new[] { "\"powerful (\"", "'powerful )'", "\"powerful \\\" (\"" })
    {
        var link = DocumentParser.Parse($"[Read](https://example.org {title}) now.", "markdown");
        Check(link.Units is [{ Text: "Read now." }] && DocumentParser.Analyze(link.Units).Length == 0 &&
            link.Html.Contains("<a href=\"https://example.org\" data-voice-href=\"https://example.org\">Read</a> now."),
            $"MarkdownLinks quoted title {title}");
    }
    const string source = "> „[Überblick 😀](https://example.org/a(b)/powerful)“ und Text.";
    var parsed = DocumentParser.Parse(source, "markdown");
    var unit = parsed.Units.Single();
    const string quote = "Überblick 😀";
    var label = parsed.MapSpan(unit.Id, 1, 1 + quote.Length);
    Check(unit.Text == "„Überblick 😀“ und Text." && source[label.Start..label.End] == quote &&
        parsed.Html.Contains("href=\"https://example.org/a(b)/powerful\"") &&
        DocumentParser.Analyze(parsed.Units).Length == 0, "MarkdownLinks balanced destination and exact label");
}

void StructuredProse()
{
    const string markdown = "- `powerful` [Leistungsstark](https://example.org)\n1. “Powerful” words.";
    var list = DocumentParser.Parse(markdown, "markdown");
    Check(list.Html.Contains("<ul><li>") && list.Html.Contains("<ol><li>") &&
        DocumentParser.Analyze(list.Units).Select(f => f.Quote).SequenceEqual(["Leistungsstark", "Powerful"]),
        "StructuredProse list labels and quotes include prose and exclude code");
    const string html = "<table><tr><th>Deutsch</th><td>nahtlos</td><td><code>powerful</code>effortless</td></tr></table>";
    var table = DocumentParser.Parse(html, "html");
    Check(DocumentParser.Analyze(table.Units).Select(f => f.Quote).SequenceEqual(["nahtlos", "effortless"]),
        "StructuredProse table cells exclude code");
}

void ModelOutput()
{
    const string source = "Text.";
    var parsed = DocumentParser.Parse(source, "markdown");
    var document = new DocumentDetail("doc", "test.md", "Test", "markdown", "en", "v1", 1, 0, 0,
        source, parsed.Html, parsed.Units, [], [], 0, new(1, 1, 0, []));
    const string valid = """{"schemaVersion":1,"documentVersion":"v1","reviewedUnitIds":["u-0"],"findings":[],"notes":[]}""";
    void Accept(string name, string reply)
    {
        try
        {
            var review = RunnerReviewService.ValidateOutput(reply, document, "r", "cli", "model");
            Check(review.ReviewedUnitIds.SequenceEqual(["u-0"]), $"ModelOutput accepts {name}");
        }
        catch (ApiError error) when (error.Status == 422) { Check(false, $"ModelOutput {name} returned 422"); }
    }

    Accept("review alone", valid);
    Accept("fenced review", "```json\n" + valid + "\n```");
    Accept("plain sentence", "Die Prüfung ist fertig.\n" + valid);
    Accept("flat label", """{"label":"done"}""" + valid);
    Accept("nested unit list", """{"units":["a","b"]}""" + "\n" + valid);
    Accept("quoted unit list", "Reviewed [\"u-0\"].\n" + valid);
    Accept("brace label", "Checked {review}.\n" + valid);
    Accept("prefaced fence", "[info] Done.\n```json\n" + valid + "\n```");
    Accept("mixed values", """true null 42 "escaped \" [ {" [{"units":[1,2]}]""" + valid);
    Accept("complete numbers", "-1.25e+3\n0" + valid);
    Accept("numbered prose", "Reviewed 2 units in 10ms.\n" + valid);
    Accept("bullet list", "- Checked wording\n- Checked claims\n" + valid);
    Accept("numbered list", "1. Check wording\n2. Check claims\n" + valid);
    Accept("date", "Geprüft am 2026-12-31\n" + valid);
    Accept("version", "Version 1.2.0\n" + valid);
    Accept("bracketed remark", "[see below]\n" + valid);
    Accept("truncated exponent", "1e+\n" + valid);
    Accept("truncated fraction", "-2.\n" + valid);
    Accept("last review", """{"schemaVersion":0}""" + valid);
    Accept("depth 32", new string('[', 32) + new string(']', 32) + valid);

    var longReply = new string('x', 200_000) + valid;
    var timer = System.Diagnostics.Stopwatch.StartNew();
    Accept("long preface", longReply);
    Check(timer.Elapsed < TimeSpan.FromSeconds(2), $"ModelOutput long preface took {timer.ElapsedMilliseconds} ms");

    foreach (var (name, reply) in new[] {
        ("cut off", valid[..(valid.Length / 2)]), ("missing closing brace", valid[..^1]),
        ("invalid", "invalid"), ("empty", ""), ("missing schemaVersion", """{"units":["a"]}"""),
        ("truncated wrapper", "{\"review\":" + valid), ("truncated array", "[null,\n" + valid),
        ("quoted remark", "[see \"below\"]\n" + valid), ("nested remark", "[see [below]]\n" + valid),
        ("truncated string", "\"unfinished " + valid), ("closed wrapper", "{\"review\":" + valid + "}"),
        ("trailing text", valid + " done"), ("trailing object", valid + "{}"),
        ("trailing truncated value", valid + "["), ("depth 33", new string('[', 33) + new string(']', 33) + valid) })
    {
        var rejected = false;
        try { RunnerReviewService.ValidateOutput(reply, document, "r", "cli", "model"); }
        catch (ApiError error) when (error.Status == 422 && error.Message == "Modellantwort enthält kein gültiges abschließendes Review-JSON.") { rejected = true; }
        Check(rejected, $"ModelOutput rejects {name}");
    }
}

MarkdownFences();
MarkdownLinks();
StructuredProse();
ModelOutput();
return failures == 0 ? 0 : 1;
