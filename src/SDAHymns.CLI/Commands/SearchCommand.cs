using System.Diagnostics;
using CommandLine;
using SDAHymns.Core.Services;

namespace SDAHymns.CLI.Commands;

[Verb("search", HelpText = "Search hymns the way the app does: by number, title and lyrics")]
public class SearchCommand
{
    [Value(0, Required = true, MetaName = "query", HelpText = "What to search for")]
    public string Query { get; set; } = string.Empty;

    [Option('c', "category", Required = false, HelpText = "Book slug (crestine, tineret, ...); all books when omitted")]
    public string? Category { get; set; }
}

public class SearchCommandHandler(ISearchService search)
{
    public async Task<int> ExecuteAsync(SearchCommand options)
    {
        await search.SearchAsync("warm up", options.Category);   // builds the index once
        var watch = Stopwatch.StartNew();
        var results = await search.SearchAsync(options.Query, options.Category);
        watch.Stop();

        Console.WriteLine($"\"{options.Query}\" in {watch.Elapsed.TotalMilliseconds:0.0} ms");
        foreach (var hit in results.ByNumber)
        {
            Console.WriteLine($"  NUMBER   {hit.CategorySlug,-11} {hit.Number,4}  {hit.Title}");
        }

        Console.WriteLine($"TITLES ({results.Titles.Count})");
        foreach (var hit in results.Titles.Take(8))
        {
            Console.WriteLine($"  {hit.Tier,-10} {(hit.ExactForm ? "exact" : ""),-5} {hit.CategorySlug,-11} {hit.Number,4}  {hit.Title}");
        }

        Console.WriteLine($"LYRICS ({results.Lyrics.Count})");
        foreach (var hit in results.Lyrics.Take(8))
        {
            Console.WriteLine($"  {hit.Tier,-10} {(hit.ExactForm ? "exact" : ""),-5} {hit.CategorySlug,-11} {hit.Number,4}  {hit.Caption} {hit.Line}");
        }

        return 0;
    }
}
