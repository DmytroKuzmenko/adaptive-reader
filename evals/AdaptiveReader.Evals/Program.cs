using System.Globalization;
using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Evals;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

// Usage (from the repository root, see evals/README.md):
//   dotnet run --project evals/AdaptiveReader.Evals -- --provider fake --out /tmp/report.md
//   OPENROUTER_API_KEY=... dotnet run --project evals/AdaptiveReader.Evals -- --provider openrouter --max-cost <USD>
// Without --model every candidate of evals/candidates.json runs; with --model only that one.
// Exit codes: 0 finished, 2 refused before any call, 3 stopped early (the report is still written).
var options = Arguments.Parse(args);
var root = Arguments.FindRepositoryRoot();
var dataset = Dataset.Load(Path.Combine(root, options.GetValueOrDefault("dataset", "evals/datasets/explanations.jsonl")));
if (options.TryGetValue("limit", out var limitText) && int.TryParse(limitText, out var limit))
{
    dataset = dataset with { Cases = dataset.Cases.Take(limit).ToList() };
}

// The application's price table (DECISIONS D16) plus the prices of the candidates.
var pricing = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(root, "src/AdaptiveReader.Api/appsettings.json"), optional: true)
    .Build()
    .GetSection(PricingOptions.SectionName)
    .Get<PricingOptions>() ?? new PricingOptions();
var candidates = CandidateSet.Load(Path.Combine(root, "evals/candidates.json"));
candidates.AddPricesTo(pricing);

var providerName = options.GetValueOrDefault("provider", "fake").ToLowerInvariant();
if (providerName is not ("fake" or "openrouter" or "openai"))
{
    return Refuse("--provider must be fake, openrouter, or openai.");
}

decimal? maxCost = null;
if (options.TryGetValue("max-cost", out var maxCostText))
{
    if (!decimal.TryParse(maxCostText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var usd))
    {
        return Refuse("--max-cost must be an amount in USD, for example 1.50.");
    }

    maxCost = usd;
}

var spending = new SpendingLimit(maxCost);
var isFake = providerName == "fake";
var single = options.GetValueOrDefault("model");
if (single is null && providerName == "openai")
{
    return Refuse("--model is required for openai: the candidates are OpenRouter ids.");
}

if (single is not null)
{
    candidates = candidates with { Candidates = [single] };
}

var judgeModel = options.GetValueOrDefault("judge-model") ?? (providerName == "openai" ? single! : candidates.Judge);
candidates = candidates with { Judge = judgeModel };

try
{
    // Before the key: a refusal must not depend on it.
    EvalRunner.RequireLimitAndPrices(providerName, spending, pricing, [.. candidates.Candidates, judgeModel]);

    string? key = null;
    if (!isFake)
    {
        // Keys come from the environment only (never the command line or a file).
        var keyVariable = providerName == "openrouter" ? "OPENROUTER_API_KEY" : "OPENAI_API_KEY";
        key = Environment.GetEnvironmentVariable(keyVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            return Refuse($"Set {keyVariable}.");
        }
    }

    ExplanationOptions ClientOptions(string id) => new() { Type = providerName == "openrouter" ? "OpenRouter" : "OpenAI", ApiKey = key, Model = id, TimeoutSeconds = 60 };
    // The client is bound to its model and to the price it may cost.
    IExplanationProvider CreateProvider(string id) => isFake
        ? new FakeExplanationProvider()
        : new ChatClientExplanationProvider(
            OpenAIChatClientFactory.Create(ClientOptions(id), maxPrice: pricing.Find(id)),
            ClientOptions(id),
            NullLogger<ChatClientExplanationProvider>.Instance);
    IJudge judge = isFake
        ? new FakeJudge(judgeModel)
        : new ChatJudge(OpenAIChatClientFactory.Create(ClientOptions(judgeModel), maxPrice: pricing.Find(judgeModel)), judgeModel);

    string report;
    string name;
    bool complete;
    DateTimeOffset startedAt;
    if (single is null)
    {
        Console.WriteLine(ComparisonWriter.Plan(candidates, dataset));
        var comparison = await Comparison.RunAsync(candidates, dataset, providerName, CreateProvider, judge, pricing, spending, Console.Out, CancellationToken.None);
        (report, name, complete, startedAt) = (ComparisonWriter.Render(comparison), "comparison", comparison.Complete, comparison.StartedAt);
    }
    else
    {
        var run = await new EvalRunner(CreateProvider(single), judge, pricing, Console.Out, spending).RunAsync(dataset, providerName, single, CancellationToken.None);
        (report, name, complete, startedAt) = (ReportWriter.Render(run), Arguments.Slug(single), run.Stopped == StopReason.None, run.StartedAt);
    }

    var output = options.GetValueOrDefault("out") ?? Path.Combine(root, "evals/reports", $"{startedAt:yyyy-MM-dd}-{name}.md");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
    await File.WriteAllTextAsync(output, report);
    Console.WriteLine($"Report: {output}");
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Counted as spent: ${spending.SpentUsd:0.0000}{(isFake ? " (fake, nothing was paid)" : string.Empty)}"));
    return complete ? 0 : 3;
}
catch (PaidRunRefusedException ex)
{
    return Refuse(ex.Message);
}

static int Refuse(string reason)
{
    Console.Error.WriteLine(reason);
    return 2;
}
