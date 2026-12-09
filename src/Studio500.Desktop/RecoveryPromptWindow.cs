// Copyright (c) Bartlow Enterprises. All rights reserved.
// Crash recovery prompt (5 Dec 2026). RSLogix 500: "After attempting to open a project after a power failure the software prompts
// you with choices": open the auto-saved file (keeping the edits made before the interruption) or the last backup made by Save
// (LG500-GR002J-EN-E p. 35; help 199559). The third choice (Discard autosave) and the wording are our design.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Studio500.Ladder;

namespace Studio500.Desktop;

public enum RecoveryChoice { Recover, OpenSaved, Discard }

public sealed class RecoveryPromptWindow : Window
{
    public const string WindowTitle = "Recover unsaved changes?";
    public static RecoveryPromptWindow? Current { get; private set; }
    public RecoveryChoice Choice { get; private set; } = RecoveryChoice.OpenSaved;
    public Button RecoverButton { get; } = new() { Name = "RecoverBtn", Content = "Recover autosaved edits", MinWidth = 170, IsDefault = true };
    public Button SavedButton { get; } = new() { Name = "OpenSavedBtn", Content = "Open last saved", MinWidth = 130 };
    public Button DiscardButton { get; } = new() { Name = "DiscardBtn", Content = "Discard autosave", MinWidth = 130 };
    public string Message { get; }

    public RecoveryPromptWindow(RecoveryOffer offer)
    {
        Title = WindowTitle; Width = 560; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Message = Path.GetFileName(offer.ProjectPath) + " was not closed normally (a crash or power loss). Studio 500 auto-saved edits at " +
            offer.SavedLocal.ToString("h:mm:ss tt, MMM d") + " that were never saved to the project file.\n\n" +
            "Recover autosaved edits: open them now (the project file is not changed until you Save).\n" +
            "Open last saved: open the project as last saved and keep the autosave for next time.\n" +
            "Discard autosave: open the project as last saved and delete the autosave.";
        RecoverButton.Click += (_, _) => Choose(RecoveryChoice.Recover);
        SavedButton.Click += (_, _) => Choose(RecoveryChoice.OpenSaved);
        DiscardButton.Click += (_, _) => Choose(RecoveryChoice.Discard);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(RecoverButton); row.Children.Add(SavedButton); row.Children.Add(DiscardButton);
        var stack = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        stack.Children.Add(new TextBlock { Text = Message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        stack.Children.Add(row);
        Content = stack;
        Opened += (_, _) => Current = this;
        Closed += (_, _) => { if (Current == this) Current = null; };
        Ui.Track(this, WindowTitle, Message);
    }

    public void Choose(RecoveryChoice c) { Choice = c; Close(); }
}
