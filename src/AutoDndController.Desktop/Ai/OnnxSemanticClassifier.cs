using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoDndController.Interfaces;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace AutoDndController.Desktop.Ai;

public sealed partial class OnnxSemanticClassifier :
    ILocalSemanticClassifier, IDisposable
{
    private const int MaxSeqLen = 64;
    private const int BosId = 0;
    private const int EosId = 2;
    private const int UnkId = 3;

    private readonly InferenceSession _session;
    private readonly Dictionary<string, (int Id, float Score)> _vocab;
    private readonly Dictionary<string, (int Id, float Score)>
        .AlternateLookup<ReadOnlySpan<char>> _vocabLookup;
    private readonly int _maxPieceLen;
    private readonly bool _needsTokenTypeIds;
    private readonly string _outputName;
    private readonly float[][] _workPrototypes;
    private readonly float[][] _nonWorkPrototypes;

    private int _inferenceCount;

    public long LastInferenceMs { get; private set; }
    public float LastScore { get; private set; }
    public string LastTitle { get; private set; } = string.Empty;
    public int InferenceCount => Volatile.Read(ref _inferenceCount);

    public OnnxSemanticClassifier(string modelDir)
    {
        string onnxPath = Path.Combine(modelDir, "model_quantized.onnx");
        string tokPath = Path.Combine(modelDir, "tokenizer.json");

        var opts = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount)
        };
        _session = new InferenceSession(onnxPath, opts);
        _needsTokenTypeIds =
            _session.InputMetadata.ContainsKey("token_type_ids");
        _outputName = _session.OutputMetadata.ContainsKey("last_hidden_state")
            ? "last_hidden_state"
            : _session.OutputMetadata.Keys.First();

        (_vocab, _maxPieceLen) = LoadUnigramVocab(tokPath);
        _vocabLookup = _vocab.GetAlternateLookup<ReadOnlySpan<char>>();

        string[] workSeeds =
        [
            "passage: 소프트웨어 개발 프로그래밍 코드 작성 디버깅 버전 관리",
            "passage: 프로그래밍 언어 공식 기술 문서 개발 블로그 동작 원리 가이드",
            "passage: 컴퓨터공학 강의 알고리즘 공부 데이터베이스 이론 튜토리얼",
            "passage: 전공 과제 보고서 작성 논문 학술 연구 자료 문서 정리"
        ];
        string[] nonWorkSeeds =
        [
            "passage: 유튜브 예능 브이로그 웃긴 영상 먹방 방송 클립 시청",
            "passage: 온라인 쇼핑몰 특가 할인 상품 구매 장바구니 배송 조회",
            "passage: 웹툰 만화 웹소설 영화 드라마 스트리밍 감상",
            "passage: 게임 경기 하이라이트 e스포츠 커뮤니티 소셜 미디어 짧은 영상"
        ];

        _workPrototypes = workSeeds.Select(Embed).ToArray();
        _nonWorkPrototypes = nonWorkSeeds.Select(Embed).ToArray();
        GC.Collect(2, GCCollectionMode.Optimized, false);
    }

    public float PredictWorkScore(string title)
    {
        var sw = Stopwatch.StartNew();
        float[] vec = Embed($"query: {title}");
        float workSim = TopTwoMean(_workPrototypes, vec);
        float nonWorkSim = TopTwoMean(_nonWorkPrototypes, vec);
        double margin = workSim - nonWorkSim;

        double prob = 1.0 / (1.0 + Math.Exp(-60.0 * (margin + 0.005)));
        float score = (float)Math.Clamp(prob, 0.0, 1.0);
        sw.Stop();

        LastInferenceMs = sw.ElapsedMilliseconds;
        LastScore = score;
        LastTitle = title;
        Interlocked.Increment(ref _inferenceCount);
        return score;
    }

    public void Dispose() => _session.Dispose();

    private float[] Embed(string text)
    {
        long[] inputIds = Encode(text);
        int len = inputIds.Length;
        long[] attnMask = new long[len];
        Array.Fill(attnMask, 1L);

        var inputs = new List<NamedOnnxValue>(3)
        {
            NamedOnnxValue.CreateFromTensor(
                "input_ids", new DenseTensor<long>(inputIds, [1, len])),
            NamedOnnxValue.CreateFromTensor(
                "attention_mask", new DenseTensor<long>(attnMask, [1, len]))
        };
        if (_needsTokenTypeIds)
        {
            long[] types = new long[len];
            inputs.Add(NamedOnnxValue.CreateFromTensor(
                "token_type_ids", new DenseTensor<long>(types, [1, len])));
        }

        using var outputs = _session.Run(inputs);
        Tensor<float> hidden = outputs
            .First(r => r.Name == _outputName)
            .AsTensor<float>();
        return MeanPoolAndNormalize(hidden, len);
    }

    private long[] Encode(string rawText)
    {
        string cleaned = MultiSpaceRegex().Replace(rawText.Trim(), " ");
        if (cleaned.Length == 0)
        {
            return [BosId, EosId];
        }

        string norm = (" " + cleaned).Replace(' ', '\u2581');
        int n = norm.Length;
        double[] bestScore = new double[n + 1];
        int[] prevIdx = new int[n + 1];
        int[] bestId = new int[n + 1];
        Array.Fill(bestScore, double.NegativeInfinity);
        bestScore[0] = 0.0;

        ReadOnlySpan<char> span = norm.AsSpan();
        for (int i = 0; i < n; i++)
        {
            if (double.IsNegativeInfinity(bestScore[i])) continue;
            int maxTake = Math.Min(_maxPieceLen, n - i);
            bool matched = false;
            for (int l = 1; l <= maxTake; l++)
            {
                if (_vocabLookup.TryGetValue(span.Slice(i, l), out var entry))
                {
                    matched = true;
                    double cand = bestScore[i] + entry.Score;
                    if (cand > bestScore[i + l])
                    {
                        bestScore[i + l] = cand;
                        prevIdx[i + l] = i;
                        bestId[i + l] = entry.Id;
                    }
                }
            }
            if (!matched)
            {
                int step = Char.IsHighSurrogate(span[i]) && i + 1 < n ? 2 : 1;
                double cand = bestScore[i] - 100.0;
                if (cand > bestScore[i + step])
                {
                    bestScore[i + step] = cand;
                    prevIdx[i + step] = i;
                    bestId[i + step] = UnkId;
                }
            }
        }

        var rev = new List<int>(64);
        for (int pos = n; pos > 0; pos = prevIdx[pos])
        {
            rev.Add(bestId[pos]);
        }
        rev.Reverse();

        int bodyCount = Math.Min(rev.Count, MaxSeqLen - 2);
        long[] ids = new long[bodyCount + 2];
        ids[0] = BosId;
        for (int i = 0; i < bodyCount; i++)
        {
            ids[i + 1] = rev[i];
        }
        ids[bodyCount + 1] = EosId;
        return ids;
    }

    private static float[] MeanPoolAndNormalize(Tensor<float> hidden, int len)
    {
        int dim = hidden.Dimensions[2];
        float[] vec = new float[dim];
        for (int i = 0; i < len; i++)
        {
            for (int j = 0; j < dim; j++)
            {
                vec[j] += hidden[0, i, j];
            }
        }

        double sqSum = 0.0;
        for (int j = 0; j < dim; j++)
        {
            vec[j] /= len;
            sqSum += vec[j] * vec[j];
        }
        float norm = (float)Math.Sqrt(sqSum);
        if (norm > 0f)
        {
            for (int j = 0; j < dim; j++) vec[j] /= norm;
        }
        return vec;
    }

    private static float TopTwoMean(float[][] prototypes, float[] vec)
    {
        float top1 = float.NegativeInfinity;
        float top2 = float.NegativeInfinity;
        foreach (float[] p in prototypes)
        {
            float sim = 0f;
            for (int i = 0; i < vec.Length; i++) sim += p[i] * vec[i];
            if (sim > top1) { top2 = top1; top1 = sim; }
            else if (sim > top2) { top2 = sim; }
        }
        return 0.5f * (top1 + top2);
    }

    private static (Dictionary<string, (int Id, float Score)>, int MaxLen)
        LoadUnigramVocab(string tokenizerJsonPath)
    {
        byte[] bytes = File.ReadAllBytes(tokenizerJsonPath);
        var reader = new Utf8JsonReader(bytes);
        var vocab = new Dictionary<string, (int Id, float Score)>(250002);
        int maxLen = 1;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName &&
                reader.ValueTextEquals("vocab"))
            {
                reader.Read(); // StartArray
                int idx = 0;
                while (reader.Read() &&
                       reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartArray) continue;
                    reader.Read();
                    string piece = reader.GetString() ?? string.Empty;
                    reader.Read();
                    float score = reader.GetSingle();
                    reader.Read(); // EndArray

                    if (idx >= 4 && !string.IsNullOrEmpty(piece))
                    {
                        vocab.TryAdd(piece, (idx, score));
                        if (piece.Length > maxLen) maxLen = piece.Length;
                    }
                    idx++;
                }
                break;
            }
        }
        return (vocab, Math.Min(maxLen, 32));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();
}
