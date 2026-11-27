/*
 * 최초 작성자 : 김동준 (22212048)
 * 최초 작성일 : 2026.11.27.
 * 최초 변경일 : 2026.11.27.
 * 목적 : 2단계 맥락 분류, 캐시, 워킹셋 판별용 Unit 2 구현
 * 개정 이력 : 김동준, 2026.11.27.(ver. 01) 신규 작성
 */

using System.Diagnostics;
using AutoDndController.Interfaces;
using AutoDndController.Models;

namespace AutoDndController.Units;

public sealed class ContextAnalyzerUnit : IContextAnalyzer
{
    public const int MaxCacheSize = 500;
    public const int MaxWorkingSetSize = 5;
    public const float WorkScoreThreshold = 0.70f;
    public const int MaxInferenceMs = 50;

    private readonly ILocalSemanticClassifier _classifier;
    private readonly IStateController _stateController;
    private Dictionary<string, Category> _ruleTable;
    private readonly Dictionary<string, ContextResult> _cache = new();
    private readonly Queue<string> _cacheOrder = new();
    private readonly Queue<string> _workingSet = new();

    public int CacheCount => _cache.Count;
    public int WorkingSetCount => _workingSet.Count;

    public ContextAnalyzerUnit(
        ILocalSemanticClassifier classifier,
        IStateController stateController,
        IDictionary<string, Category>? initialRules = null)
    {
        _classifier = classifier;
        _stateController = stateController;
        _ruleTable = new Dictionary<string, Category>(
            initialRules ?? UserPolicyConfig.CreateDefault().AppRules,
            StringComparer.OrdinalIgnoreCase);
    }

    public ContextResult AnalyzeContext(
        string proc,
        string title,
        int idleSec)
    {
        Category ruleCat = ClassifyByRule(proc);
        if (ruleCat != Category.Unknown)
        {
            bool work = ruleCat == Category.Work;
            float score = work ? 1.0f : 0.0f;
            return Complete(proc, work, score, idleSec);
        }

        if (_cache.TryGetValue(title, out ContextResult? hit))
        {
            return Complete(proc, hit.IsWork, hit.Score, idleSec);
        }

        float inferred = InferByLocalModel(title);
        if (inferred < 0f)
        {
            // 추론 지연 초과나 예외 시 중립 처리해 세션을 보존한다.
            return new ContextResult(false, false, 0f, true);
        }

        bool isWork = inferred >= WorkScoreThreshold;
        var created = new ContextResult(isWork, isWork, inferred);
        CacheTitleResult(title, created);
        return Complete(proc, isWork, inferred, idleSec);
    }

    public void ReloadRules(IDictionary<string, Category> rules)
    {
        _ruleTable = new Dictionary<string, Category>(
            rules,
            StringComparer.OrdinalIgnoreCase);
    }

    internal Category ClassifyByRule(string proc)
    {
        return _ruleTable.TryGetValue(proc, out Category cat)
            ? cat
            : Category.Unknown;
    }

    internal float InferByLocalModel(string title)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            float score = _classifier.PredictWorkScore(title);
            sw.Stop();
            if (sw.ElapsedMilliseconds > MaxInferenceMs || score < 0f)
            {
                return -1.0f;
            }
            return score;
        }
        catch
        {
            return -1.0f;
        }
    }

    internal bool UpdateWorkingSet(string proc, bool isWork)
    {
        // 비업무 창은 워킹셋에 포함하지 않는다.
        if (!isWork)
        {
            return false;
        }

        bool exists = _workingSet.Any(x =>
            string.Equals(x, proc, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            if (_workingSet.Count >= MaxWorkingSetSize)
            {
                _workingSet.Dequeue();
            }
            _workingSet.Enqueue(proc);
        }
        return true;
    }

    private ContextResult Complete(
        string proc,
        bool isWork,
        float score,
        int idleSec)
    {
        bool inWorkingSet = UpdateWorkingSet(proc, isWork);
        _stateController.EvaluateState(isWork, inWorkingSet, idleSec);
        return new ContextResult(isWork, inWorkingSet, score);
    }

    private void CacheTitleResult(string title, ContextResult result)
    {
        if (!_cache.ContainsKey(title))
        {
            while (_cache.Count >= MaxCacheSize &&
                   _cacheOrder.Count > 0)
            {
                string oldest = _cacheOrder.Dequeue();
                _cache.Remove(oldest);
            }
            _cacheOrder.Enqueue(title);
        }
        _cache[title] = result;
    }
}
