using System.Text;
using AgentEvals.Evaluation.Dataset;
using AgentEvals.Evaluation.Execution;
using AgentEvals.Evaluation.Gate;
using AgentEvals.Evaluation.Reporting;
using AgentEvals.Runner;

Console.OutputEncoding = Encoding.UTF8;

try
{
    var arguments = RunnerArguments.Parse(args);
    if (arguments.ShowHelp)
    {
        Console.WriteLine(RunnerArguments.Usage);
        return 0;
    }

    var dataset = GoldenDataset.Load(Path.Combine(arguments.EvalsDirectory, "golden.json"));
    var policy = GateFiles.LoadPolicy(Path.Combine(arguments.EvalsDirectory, "gate.json"));
    var baseline = GateFiles.LoadBaseline(arguments.BaselinePath);
    var options = ModelFactory.CreateOptions(arguments, Environment.GetEnvironmentVariable);
    var today = DateOnly.FromDateTime(DateTime.UtcNow);

    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cancellation.Cancel();
    };

    var run = await new EvalRunner(dataset, options).RunAsync(cancellation.Token);
    var gate = RegressionGate.Evaluate(run, policy, baseline, today);

    if (arguments.UpdateBaseline && gate.ContractFailures.Count == 0)
    {
        // Yeni referans da mutlak eşikleri sağlamalıdır; kötüleşmiş bir koşu baseline yapılarak gizlenemez.
        var candidate = RegressionGate.CreateBaseline(run, today);
        gate = RegressionGate.Evaluate(run, policy, candidate, today);
        if (gate.Passed)
        {
            GateFiles.SaveBaseline(arguments.BaselinePath, candidate);
            baseline = candidate;
            Console.WriteLine($"Baseline yenilendi: {arguments.BaselinePath}");
        }
    }

    EvalReport.Write(arguments.OutputDirectory, run, gate, baseline);
    Console.WriteLine(EvalReport.ToMarkdown(run, gate, baseline));
    Console.WriteLine($"Raporlar: {Path.GetFullPath(arguments.OutputDirectory)}");
    return gate.Passed ? 0 : 1;
}
catch (Exception exception) when (exception is ConfigurationException or InvalidDataException or IOException)
{
    Console.Error.WriteLine($"Yapılandırma hatası: {exception.Message}");
    return 2;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Koşu iptal edildi.");
    return 2;
}
