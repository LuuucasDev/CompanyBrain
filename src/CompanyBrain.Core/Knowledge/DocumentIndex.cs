namespace CompanyBrain.Core.Knowledge;

public sealed record DocumentSection(string Document, string Section, string Text);

public sealed record DocumentHit(string Document, string Section, string Text, double Score);

/// <summary>Section-level BM25 index over the company's Markdown documents.</summary>
public sealed class DocumentIndex
{
    private const double K1 = 1.2;
    private const double B = 0.75;
    private readonly List<(DocumentSection Section, Dictionary<string, int> Tf, int Length)> _items = [];
    private readonly Dictionary<string, int> _df = [];
    private readonly double _avg;

    public DocumentIndex(IEnumerable<DocumentSection> sections)
    {
        foreach (var s in sections)
        {
            var tokens = TextNormalizer.Tokenize($"{s.Document} {s.Section} {s.Text}");
            var tf = tokens.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
            foreach (var t in tf.Keys) _df[t] = _df.GetValueOrDefault(t) + 1;
            _items.Add((s, tf, tokens.Count));
        }
        _avg = _items.Count == 0 ? 1 : _items.Average(i => i.Length);
    }

    public int Count => _items.Count;

    public IReadOnlyList<DocumentHit> Search(string query, int top)
    {
        var terms = TextNormalizer.Tokenize(query).Distinct().ToList();
        return _items
            .Select(i =>
            {
                double score = 0;
                foreach (var t in terms)
                {
                    if (!i.Tf.TryGetValue(t, out var f)) continue;
                    var idf = Math.Log(1 + (_items.Count - _df[t] + 0.5) / (_df[t] + 0.5));
                    score += idf * f * (K1 + 1) / (f + K1 * (1 - B + B * i.Length / _avg));
                }
                return new DocumentHit(i.Section.Document, i.Section.Section, i.Section.Text, Math.Round(score, 3));
            })
            .Where(h => h.Score > 0).OrderByDescending(h => h.Score).Take(top).ToList();
    }

    public static DocumentIndex FromMarkdownFiles(string directory)
    {
        var sections = new List<DocumentSection>();
        foreach (var file in Directory.GetFiles(directory, "*.md").Order())
        {
            var lines = File.ReadAllLines(file);
            var title = lines.FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim() ?? Path.GetFileNameWithoutExtension(file);
            string? section = null;
            var body = new List<string>();
            void Flush()
            {
                if (section is not null && body.Count > 0) sections.Add(new DocumentSection(title, section, string.Join("\n", body).Trim()));
                body.Clear();
            }
            foreach (var line in lines.Skip(1))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal)) { Flush(); section = line[3..].Trim(); }
                else if (line.Trim().Length > 0) body.Add(line.Trim());
            }
            Flush();
        }
        return new DocumentIndex(sections);
    }
}
