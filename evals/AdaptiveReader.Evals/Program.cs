using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Evals;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

// Usage (from the repository root, see evals/README.md):
//   dotnet run --project evals/AdaptiveReader.Evals -- --provider fake --out /tmp/report.md
//   OPENROUTER_API_KEY=... dotnet run --project evals/AdaptiveReader.Evals -- --provider openrouter --model <vendor/model> [--judge-model <vendor/model>]
var options = Arguments.Parse(args);
var root = Arguments.FindRepositoryRoot();
var dataset = Dataset.Load(Path.Combine(root, options.GetValueOrDefault("dataset", "evals/datasets/explanations.jsonl")));
if (options.TryGetValue("limit", out var limitText) && int.TryParse(limitText, out var limit))
{
    dataset = dataset with { Cases = dataset.Cases.Take(limit).ToList() };
}

// The same price table as the application (DECISIONS D16): src/AdaptiveReader.Api/appsettings.json, Providers:Pricing.
var pricing = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(root, "src/AdaptiveReader.Api/appsettings.json"), optional: true)
    .Build()
    .GetSection(PricingOptions.SectionName)
    .Get<PricingOptions>() ?? new PricingOptions();

var providerName = options.GetValueOrDefault("provider", "fake").ToLowerInvariant();
IExplanationProvider provider;
IJudge judge;
string model;
switch (providerName)
{
    case "fake":
        provider = new FakeExplanationProvider();
        judge = new FakeJudge();
        model = FakeExplanationProvider.ModelName;
        break;
    case "openrouter" or "openai":
        // Keys come from the environment only (never the command line or a file).
        var keyVariable = providerName == "openrouter" ? "OPENROUTER_API_KEY" : "OPENAI_API_KEY";
        var key = Environment.GetEnvironmentVariable(keyVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            Console.Error.WriteLine($"Set {keyVariable}.");
            return 2;
        }

        model = options.GetValueOrDefault("model") ?? throw new ArgumentException($"--model is required for {providerName}.");
        var type = providerName == "openrouter" ? "OpenRouter" : "OpenAI";
        ExplanationOptions ClientOptions(string id) => new() { Type = type, ApiKey = key, Model = id, TimeoutSeconds = 60 };
        var explanationOptions = ClientOptions(model);
        provider = new ChatClientExplanationProvider(
            OpenAIChatClientFactory.Create(explanationOptions),
            explanationOptions,
            NullLogger<ChatClientExplanationProvider>.Instance);
        // The client is bound to its model, so the judge gets its own client.
        var judgeModel = options.GetValueOrDefault("judge-model", model);
        judge = new ChatJudge(OpenAIChatClientFactory.Create(ClientOptions(judgeModel)), judgeModel);
        break;
    default:
        Console.Error.WriteLine("--provider must be fake, openrouter, or openai.");
        return 2;
}

var run = await new EvalRunner(provider, judge, pricing, Console.Out).RunAsync(dataset, providerName, model, CancellationToken.None);
var report = ReportWriter.Render(run);
var output = options.GetValueOrDefault("out")
    ?? Path.Combine(root, "evals/reports", $"{run.StartedAt:yyyy-MM-dd}-{Arguments.Slug(model)}.md");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
await File.WriteAllTextAsync(output, report);
Console.WriteLine($"Report: {output}");
Console.WriteLine($"Passed {run.Results.Count(r => r.Passed)}/{run.Results.Count}");
return 0;
