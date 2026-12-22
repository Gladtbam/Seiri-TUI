namespace SeiriTUI.ViewModels;

public enum StatusLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record StatusMessage(string Text, StatusLevel Level = StatusLevel.Info);
