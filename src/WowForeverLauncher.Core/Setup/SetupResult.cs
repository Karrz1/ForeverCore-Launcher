namespace WowForeverLauncher.Core.Setup;

public enum SetupStatus
{
    Ok,
    /// <summary>Done, but something deserves the player's attention; the wizard can go on.</summary>
    Warning,
    /// <summary>Not done. <see cref="SetupResult.Advice"/> says what to do about it.</summary>
    Failed,
    /// <summary>Not needed with the answers given so far (for example the certificates of a server the player does not run).</summary>
    Skipped,
    /// <summary>Nothing was changed: the player must answer yes or no first (the result's value holds the question's subject).</summary>
    NeedsConfirmation,
    /// <summary>Several folders fit; the player must pick one.</summary>
    NeedsChoice,
}

/// <summary>What a setup step did: a status for the program and a message (and advice) written for the player.</summary>
public record SetupResult(SetupStatus Status, string Message, string? Advice = null)
{
    public bool IsOk => Status == SetupStatus.Ok;

    /// <summary>The wizard may move on: the step worked, worked with a warning, or was not needed.</summary>
    public bool CanContinue => Status is SetupStatus.Ok or SetupStatus.Warning or SetupStatus.Skipped;
}

/// <summary>A <see cref="SetupResult"/> with the details the step found out.</summary>
public sealed record SetupResult<T>(SetupStatus Status, string Message, string? Advice, T? Value) : SetupResult(Status, Message, Advice);
