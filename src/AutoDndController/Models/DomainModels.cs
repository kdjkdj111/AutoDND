namespace AutoDndController.Models;

public enum Category
{
    Work,
    NonWork,
    Unknown
}

public enum FocusState
{
    Idle,
    Exploring,
    Active,
    Rest
}

public enum ProposalType
{
    None,
    Enter,
    Exit
}

public enum ProposalResult
{
    Accepted,
    Rejected,
    Expired
}

public sealed record WindowInfo(
    string ProcessName,
    string Title,
    DateTime FirstSeenAt);

public sealed record ContextResult(
    bool IsWork,
    bool IsWorkingSet,
    float Score,
    bool IsNeutral = false);

public sealed class UserPolicyConfig
{
    public Dictionary<string, Category> AppRules { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public int EnterSec { get; set; } = 120;
    public int ExitSec { get; set; } = 600;
    public int AwaySec { get; set; } = 900;
    public int[] CooldownMinutes { get; set; } = [15, 30, 60];

    public static UserPolicyConfig CreateDefault()
    {
        return new UserPolicyConfig
        {
            AppRules = new Dictionary<string, Category>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["devenv.exe"] = Category.Work,
                ["code.exe"] = Category.Work,
                ["winword.exe"] = Category.Work,
                ["wt.exe"] = Category.Work,
                ["kakaotalk.exe"] = Category.NonWork,
                ["discord.exe"] = Category.NonWork,
                ["steam.exe"] = Category.NonWork
            }
        };
    }
}

public sealed record StatsSummary(
    int FocusMinutes,
    int ProposalCount,
    int AcceptCount,
    double AcceptRate);

public sealed record SessionLogRecord(
    int SessionId,
    DateTime StartTime,
    DateTime EndTime,
    int DurationSeconds);
