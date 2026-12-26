namespace AgentEvals.Evaluation.Gate;

public static class GateFiles
{
    public static GatePolicy LoadPolicy(string path) => EvalJson.Read<GatePolicy>(path);

    public static Baseline? LoadBaseline(string path) => File.Exists(path) ? EvalJson.Read<Baseline>(path) : null;

    public static void SaveBaseline(string path, Baseline baseline) => EvalJson.Write(path, baseline);
}
