using CompanyBrain.Core.Data;
using CompanyBrain.Core.Knowledge;
using CompanyBrain.Core.Tools;

namespace CompanyBrain.Tests;

internal static class Fixture
{
    public static readonly CompanyData Data = DataGenerator.Generate();
    public static readonly DocumentIndex Docs = DocumentIndex.FromMarkdownFiles(Path.Combine(AppContext.BaseDirectory, "documents"));
    public static BusinessTools Tools() => new(Data, Docs);
}
