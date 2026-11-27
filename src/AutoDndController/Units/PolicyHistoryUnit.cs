/*
 * 최초 작성자 : 김동준 (22212048)
 * 최초 작성일 : 2026.11.27.
 * 최초 변경일 : 2026.11.27.
 * 목적 : 사용자 정책 관리 및 로컬 SQLite 이력 저장 Unit 5 구현
 * 개정 이력 : 김동준, 2026.11.27.(ver. 01) 신규 작성
 */

using AutoDndController.Interfaces;
using AutoDndController.Models;
using Microsoft.Data.Sqlite;

namespace AutoDndController.Units;

public sealed class PolicyHistoryUnit : IPolicyHistory
{
    public const string LocalDbPath = "./data/autodnd_local.db";

    private readonly string _dbPath;
    private readonly string _connStr;
    private readonly Func<DateTime> _clock;

    public Action<UserPolicyConfig>? OnPolicyUpdated { get; set; }

    public PolicyHistoryUnit(
        string dbPath = LocalDbPath, Func<DateTime>? clock = null)
    {
        _dbPath = dbPath;
        _connStr = $"Data Source={_dbPath};Pooling=False";
        _clock = clock ?? (() => DateTime.Now);
        InitializeSchema();
    }

    public UserPolicyConfig LoadUserPolicy()
    {
        try
        {
            using var conn = OpenConn();
            UserPolicyConfig? cfg = ReadPolicy(conn);
            if (cfg is null)
            {
                cfg = UserPolicyConfig.CreateDefault();
                WritePolicy(conn, cfg);
            }
            return cfg;
        }
        catch (SqliteException)
        {
            // 손상된 로컬 DB는 기본 정책으로 자동 복구한다.
            RecoverCorruptedDb();
            return UserPolicyConfig.CreateDefault();
        }
    }

    public void SaveUserPolicy(UserPolicyConfig config)
    {
        using var conn = OpenConn();
        WritePolicy(conn, config);
        OnPolicyUpdated?.Invoke(config);
    }

    public void SaveSessionLog(DateTime startTime, DateTime endTime)
    {
        int duration = (int)(endTime - startTime).TotalSeconds;
        if (duration <= 0) return;
        using var conn = OpenConn();
        Exec(conn, "INSERT INTO SessionLog(StartTime,EndTime,DurationSec) " +
            "VALUES($s,$e,$d)", ("$s", startTime.ToString("O")),
            ("$e", endTime.ToString("O")), ("$d", duration));
    }

    public void SaveProposalResult(ProposalType type, ProposalResult res)
    {
        using var conn = OpenConn();
        Exec(conn, "INSERT INTO ProposalLog(ProposedAt,Type,Result) " +
            "VALUES($p,$t,$r)", ("$p", _clock().ToString("O")),
            ("$t", type.ToString()), ("$r", res.ToString()));
    }

    public StatsSummary GetFocusStatistics(int days)
    {
        string cutoff = _clock().AddDays(-Math.Max(1, days)).ToString("O");
        using var conn = OpenConn();
        int sec = QueryInt(conn, "SELECT COALESCE(SUM(DurationSec),0) " +
            "FROM SessionLog WHERE StartTime >= $c", ("$c", cutoff));
        int total = QueryInt(conn, "SELECT COUNT(*) FROM ProposalLog " +
            "WHERE ProposedAt >= $c", ("$c", cutoff));
        int acc = QueryInt(conn, "SELECT COUNT(*) FROM ProposalLog " +
            "WHERE ProposedAt >= $c AND Result='Accepted'", ("$c", cutoff));
        double rate = total == 0 ? 0.0 : Math.Round(acc * 100.0 / total, 1);
        return new StatsSummary(sec / 60, total, acc, rate);
    }

    internal void InitializeSchema()
    {
        string? dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try
        {
            using var conn = OpenConn();
            CreateTables(conn);
        }
        catch (SqliteException) { RecoverCorruptedDb(); }
    }

    private SqliteConnection OpenConn()
    {
        var conn = new SqliteConnection(_connStr);
        conn.Open();
        return conn;
    }

    private static void CreateTables(SqliteConnection conn) => Exec(conn,
        "CREATE TABLE IF NOT EXISTS AppRule(ProcessName TEXT PRIMARY KEY," +
        "Category TEXT NOT NULL);CREATE TABLE IF NOT EXISTS PolicySetting(" +
        "Id INTEGER PRIMARY KEY,EnterSec INTEGER,ExitSec INTEGER," +
        "AwaySec INTEGER,CooldownText TEXT);CREATE TABLE IF NOT EXISTS " +
        "SessionLog(SessionId INTEGER PRIMARY KEY AUTOINCREMENT,StartTime " +
        "TEXT,EndTime TEXT,DurationSec INTEGER);CREATE TABLE IF NOT EXISTS " +
        "ProposalLog(ProposalId INTEGER PRIMARY KEY AUTOINCREMENT," +
        "ProposedAt TEXT,Type TEXT,Result TEXT);");

    private void RecoverCorruptedDb()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
        using var conn = OpenConn();
        CreateTables(conn);
        WritePolicy(conn, UserPolicyConfig.CreateDefault());
    }

    private static UserPolicyConfig? ReadPolicy(SqliteConnection conn)
    {
        using var cmd = BuildCmd(conn, "SELECT EnterSec,ExitSec,AwaySec," +
            "CooldownText FROM PolicySetting LIMIT 1", []);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var cfg = new UserPolicyConfig
        {
            EnterSec = r.GetInt32(0),
            ExitSec = r.GetInt32(1),
            AwaySec = r.GetInt32(2),
            CooldownMinutes =
                [.. r.GetString(3).Split(',').Select(int.Parse)]
        };
        using var rCmd = BuildCmd(conn,
            "SELECT ProcessName,Category FROM AppRule", []);
        using var rr = rCmd.ExecuteReader();
        while (rr.Read())
            cfg.AppRules[rr.GetString(0)] =
                Enum.Parse<Category>(rr.GetString(1));
        return cfg;
    }

    private static void WritePolicy(SqliteConnection c, UserPolicyConfig cfg)
    {
        using var tx = c.BeginTransaction();
        Exec(c, "DELETE FROM PolicySetting; DELETE FROM AppRule;");
        Exec(c, "INSERT INTO PolicySetting VALUES(1,$en,$ex,$aw,$cd)",
            ("$en", cfg.EnterSec), ("$ex", cfg.ExitSec),
            ("$aw", cfg.AwaySec),
            ("$cd", string.Join(",", cfg.CooldownMinutes)));
        foreach (var kv in cfg.AppRules)
            Exec(c, "INSERT INTO AppRule VALUES($p,$c)",
                ("$p", kv.Key), ("$c", kv.Value.ToString()));
        tx.Commit();
    }

    private static SqliteCommand BuildCmd(
        SqliteConnection conn, string sql, (string, object)[] ps)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
        return cmd;
    }

    private static int QueryInt(
        SqliteConnection conn, string sql, params (string, object)[] ps)
    {
        using var cmd = BuildCmd(conn, sql, ps);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static void Exec(
        SqliteConnection conn, string sql, params (string, object)[] ps)
    {
        using var cmd = BuildCmd(conn, sql, ps);
        cmd.ExecuteNonQuery();
    }
}
