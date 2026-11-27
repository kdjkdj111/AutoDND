using AutoDndController.Interfaces;
using AutoDndController.Models;
using AutoDndController.Units;

namespace AutoDndController.Desktop.Ai;

public sealed record ClassificationSnapshot(
    string ProcessName,
    string Title,
    float Score,
    bool IsWork,
    bool IsNeutral,
    string SourceLabel,
    string LatencyLabel);

public sealed class ObservedContextAnalyzer : IContextAnalyzer
{
    private readonly ContextAnalyzerUnit _inner;
    private readonly OnnxSemanticClassifier _classifier;
    private ClassificationSnapshot? _lastSnapshot;

    public ClassificationSnapshot? LastSnapshot =>
        Volatile.Read(ref _lastSnapshot);

    public ObservedContextAnalyzer(
        ContextAnalyzerUnit inner,
        OnnxSemanticClassifier classifier)
    {
        _inner = inner;
        _classifier = classifier;
    }

    public ContextResult AnalyzeContext(
        string proc,
        string title,
        int idleSec)
    {
        bool isRule = _inner.ClassifyByRule(proc) != Category.Unknown;
        int before = _classifier.InferenceCount;
        ContextResult res = _inner.AnalyzeContext(proc, title, idleSec);
        int after = _classifier.InferenceCount;

        string sourceLabel;
        string latencyLabel;
        if (res.IsNeutral)
        {
            sourceLabel = "추론 중립 (세션 유지)";
            latencyLabel = "지연/오류";
        }
        else if (isRule)
        {
            sourceLabel = res.IsWork ? "1차 규칙 · 업무" : "1차 규칙 · 비업무";
            latencyLabel = "규칙 (0 ms)";
        }
        else if (after == before)
        {
            sourceLabel = res.IsWork
                ? "캐시 · 업무 판별"
                : "캐시 · 비업무 판별";
            latencyLabel = "캐시 (0 ms)";
        }
        else
        {
            sourceLabel = res.IsWork
                ? "업무 판별 (≥ 0.70)"
                : "비업무 판별 (< 0.70)";
            latencyLabel = $"{_classifier.LastInferenceMs} ms";
        }

        var snapshot = new ClassificationSnapshot(
            proc,
            title,
            res.Score,
            res.IsWork,
            res.IsNeutral,
            sourceLabel,
            latencyLabel);
        Volatile.Write(ref _lastSnapshot, snapshot);
        return res;
    }

    public void ReloadRules(IDictionary<string, Category> rules) =>
        _inner.ReloadRules(rules);
}
