using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Usage;
using AdaptiveReader.Evals;
using AdaptiveReader.Providers.Explanations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

// Usage (from the repository root, see evals/README.md):
//   dotnet run --project evals/AdaptiveReader.Evals -- --provider fake --out /tmp/report.md
//   OPENAI_API_KEY=... dotnet run --project evals/AdaptiveReader.Evals -- --provider openai --model <id> [--judge-model <id>]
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
    case "openai":
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            Console.Error.WriteLine("Set OPENAI_API_KEY (never pass a key on the command line or commit it).");
            return 2;
        }

        model = options.GetValueOrDefault("model") ?? throw new ArgumentException("--model is required for openai.");
        var explanationOptions = new ExplanationOptions { Type = "OpenAI", ApiKey = key, Model = model, TimeoutSeconds = 60 };
        provider = new ChatClientExplanationProvider(
            OpenAIChatClientFactory.Create(explanationOptions),
            explanationOptions,
            NullLogger<ChatClientExplanationProvider>.Instance);
        var judgeModel = options.GetValueOrDefault("judge-model", model);
        // The client is bound to its model, so the judge gets its own client.
        var judgeOptions = new ExplanationOptions { Type = "OpenAI", ApiKey = key, Model = judgeModel, TimeoutSeconds = 60 };
        judge = new ChatJudge(OpenAIChatClientFactory.Create(judgeOptions), judgeModel);
        break;
    default:
        Console.Error.WriteLine("--provider must be fake or openai.");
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
