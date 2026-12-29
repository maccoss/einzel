using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The Text tab: the model's document, edited in the window.</summary>
public sealed partial class MainWindow
{
    private readonly DispatcherTimer _textRests = new() { Interval = TypingRests };

    private ModelTextViewModel? _text;

    /// <summary>Whether the box is being filled by the window and not by a person.</summary>
    private bool _fillingText;

    private TextBox TextBoxOfModel => this.FindControl<TextBox>("ModelText")!;

    private void WireText()
    {
        var box = TextBoxOfModel;
        var find = this.FindControl<TextBox>("TextFind")!;

        // The document's own line end while it is here; the file's is put back when it is kept.
        box.NewLine = "\n";

        box.TextChanged += (_, _) =>
        {
            if (!_fillingText && _text?.Type(box.Text) == true)
            {
                ShowTextState();
                _textRests.Stop();
                _textRests.Start();
            }
        };

        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty && !_fillingText)
            {
                LookAtText();
            }
        };

        _textRests.Tick += (_, _) =>
        {
            _textRests.Stop();
            _ = JudgeTextAsync();
        };

        this.FindControl<Button>("TextKeep")!.Click += (_, _) => KeepText();
        this.FindControl<Button>("TextPutBack")!.Click += (_, _) =>
        {
            _text?.PutBack();
            FillText();
        };

        find.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                GoToText(_text?.Next(find.Text, box.SelectionEnd), focus: false);
                e.Handled = true;
            }
        };

        this.FindControl<ItemsControl>("TextProblems")!.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is TextNote note)
            {
                GoToText(note.Place, focus: true);
            }
        });

        Closing += (_, e) =>
        {
            if (_text?.MayLeave("closing the window") == false)
            {
                e.Cancel = true;
                ShowTextState();
                ShowTextTab();
            }
        };
    }

    private void AdoptText(ShellSession session)
    {
        _textRests.Stop();
        _text = new ModelTextViewModel(session);
        this.FindControl<ItemsControl>("TextProblems")!.ItemsSource = _text.Problems;
        this.FindControl<ItemsControl>("TextFields")!.ItemsSource = _text.Fields;
        FillText(forget: true);
    }

    /// <summary>Puts the model's text in the box, with the cursor on the line it was on.</summary>
    /// <param name="forget">
    /// Whether what was in the box is no longer something its own Ctrl+Z may bring back: another model's text, or this
    /// one's from before a change made elsewhere. Typing that was put back may be.
    /// </param>
    private void FillText(bool forget = false)
    {
        if (_text is null)
        {
            return;
        }

        var box = TextBoxOfModel;
        var at = box.CaretIndex;

        _fillingText = true;

        try
        {
            // The box lets go of its history when undoing is turned off, and has no other way to be asked to.
            box.IsUndoEnabled = box.IsUndoEnabled && !forget;
            box.Text = _text.Text;
            box.CaretIndex = Math.Min(at, _text.Text.Length);
        }
        finally
        {
            box.IsUndoEnabled = true;
            _fillingText = false;
        }

        LookAtText();
        ShowTextState();
        _ = JudgeTextAsync();
    }

    private void FollowText()
    {
        if (_text?.Follow() == true)
        {
            FillText(forget: true);
        }
    }

    private async Task JudgeTextAsync()
    {
        if (_text is not { } text)
        {
            return;
        }

        var (of, check) = await Task.Run(text.Judging());

        if (ReferenceEquals(text, _text) && text.Judged(of, check))
        {
            ShowTextState();
        }
    }

    private void KeepText()
    {
        if (_text is null || _tree is null || _gate.Busy)
        {
            return;
        }

        // A value typed in the settings and not entered goes in first, as it does when its box is left: keeping the text
        // makes the boxes again. The text then says that the model has changed under it.
        if (_editing is { } box)
        {
            Commit(box);
        }

        var kept = _text.Keep();

        ShowTextState();

        if (kept)
        {
            _tree.Refresh();
            _current = false;
            ShowTree(refused: false);
            Changed();
            _ = JudgeTextAsync();
            _ = _redraw.RequestAsync();
        }
    }

    private void LookAtText()
    {
        _text?.Look(TextBoxOfModel.CaretIndex);

        if (_text?.Help is { } help)
        {
            Text("TextWhere", help.Path == "/" ? "The whole model" : help.Path.TrimStart('/').Replace("/", " / ", StringComparison.Ordinal) + ": " + help.Type);
            Text("TextMeans", help.Path == "/" ? "What may be written in it:" : help.Description ?? string.Empty);
        }
    }

    private void GoToText(TextPlace? place, bool focus)
    {
        if (place is null)
        {
            return;
        }

        var box = TextBoxOfModel;

        if (focus)
        {
            box.Focus();
        }

        box.CaretIndex = place.Start;
        box.SelectionStart = place.Start;
        box.SelectionEnd = place.Start + place.Length;
    }

    private void ShowTextState()
    {
        if (_text is null)
        {
            return;
        }

        var status = this.FindControl<SelectableTextBlock>("TextStatus")!;

        status.Text = _text.Status;
        status.Foreground = _text.Wrong ? Brush("#F0B0A0") : Brush("#B8B8B8");

        var idle = !_gate.Busy;

        TextBoxOfModel.IsReadOnly = !idle;
        this.FindControl<Button>("TextKeep")!.IsEnabled = this.FindControl<Button>("TextPutBack")!.IsEnabled = idle && _text.Edited;
    }

    private void ShowTextTab() =>
        this.FindControl<TabControl>("Panels")!.SelectedItem = this.FindControl<TabItem>("TextTab");
}
