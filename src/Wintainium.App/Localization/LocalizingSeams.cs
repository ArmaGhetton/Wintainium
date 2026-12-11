using Wintainium.Core.Install;
using Wintainium.Core.Logging;

namespace Wintainium.App.Localization;

/// <summary>Wraps the window's log so lines written by the Core logic reach the pane in Russian.</summary>
public sealed class LocalizingLog(ILog inner, Action? endProgress = null) : ILog
{
    public void Write(string text, LogColor color = LogColor.Default) => inner.Write(Localizer.T(text), color);

    public void Progress(string text) => inner.Progress(Localizer.T(text));

    /// <summary>Only the console log has a progress line that has to be cleared.</summary>
    public void EndProgress() => endProgress?.Invoke();
}

/// <summary>Wraps the window's dialogs so the Core logic's questions and choices are shown in Russian.</summary>
public sealed class LocalizingPrompts(IUserPrompts inner) : IUserPrompts
{
    public bool Confirm(string question, bool yesIsDefault = false) => inner.Confirm(Localizer.T(question), yesIsDefault);

    public int? Choose(string title, IReadOnlyList<string> items, string prompt)
    {
        ArgumentNullException.ThrowIfNull(items);
        return inner.Choose(Localizer.T(title), [.. items.Select(Localizer.T)], Localizer.T(prompt));
    }

    public YesNoStop AskYesNoStop(string question) => inner.AskYesNoStop(Localizer.T(question));

    public string? Ask(string question) => inner.Ask(Localizer.T(question));
}
