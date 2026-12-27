using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>Editing the model's text in the window: when it is written, what is in the journal, and what is never lost.</summary>
public sealed class ModelTextViewModelTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-shell-text").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (ShellSession Session, ModelTextViewModel Text) Open(string ends = "\n")
    {
        var path = Path.Combine(_root, "lens.json");

        File.WriteAllText(path, CatalogCommand.Read("template", "einzel-lens").ReplaceLineEndings(ends));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));

        return (session, new ModelTextViewModel(session));
    }

    private static void Judge(ModelTextViewModel text)
    {
        var (of, check) = text.Judging()();

        Assert.True(text.Judged(of, check));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void KeepingIsOneEditOfTheLinesThatChanged(string ends)
    {
        var (session, text) = Open(ends);
        var before = session.Journal.Content;

        Assert.False(text.Edited);
        Assert.False(text.Keep());

        // A toolkit's own line ends are not an edit.
        Assert.False(text.Type(text.Text.ReplaceLineEndings("\r\n")));
        Assert.True(text.Type(text.Text.Replace("\"value\": 500, \"unit\": \"Da\"", "\"value\": 800, \"unit\": \"Da\"", StringComparison.Ordinal)));
        Assert.True(text.Edited);
        Assert.Equal(before, File.ReadAllText(session.Journal.ModelPath));

        Assert.True(text.Keep());
        Assert.False(text.Edited);
        Assert.Single(session.Journal.Entries);
        Assert.Equal(
            before.Replace("\"value\": 500, \"unit\": \"Da\"", "\"value\": 800, \"unit\": \"Da\"", StringComparison.Ordinal),
            File.ReadAllText(session.Journal.ModelPath));

        // What a command can say, the journal says as one.
        Assert.Contains("--set ion/massToCharge=800", session.Actions[^1].Command, StringComparison.Ordinal);

        session.Undo();

        Assert.True(text.Follow());
        Assert.Equal(before, File.ReadAllText(session.Journal.ModelPath));
        Assert.Contains("\"value\": 500, \"unit\": \"Da\"", text.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatCannotBeReadIsNotKeptAndWhatDoesNotValidateIs()
    {
        var (session, text) = Open();
        var before = session.Journal.Content;

        text.Type(text.Text[..^10]);
        Judge(text);

        Assert.True(text.Wrong);
        Assert.StartsWith("line ", Assert.Single(text.Problems).Where, StringComparison.Ordinal);
        Assert.False(text.Keep());
        Assert.True(text.Edited);
        Assert.Equal(before, File.ReadAllText(session.Journal.ModelPath));

        text.PutBack();
        text.Type(text.Text.Replace("\"Da\"", "\"furlong\"", StringComparison.Ordinal));
        Judge(text);

        Assert.True(text.Wrong);
        Assert.NotEmpty(text.Problems);
        Assert.True(text.Keep());
    }

    [Fact]
    public void AJudgmentOfWhatWasThereBeforeIsNotShown()
    {
        var (_, text) = Open();
        var right = text.Text;

        text.Type("{");

        var judging = text.Judging();

        text.Type(right);

        var (of, check) = judging();

        Assert.False(text.Judged(of, check));
        Assert.Empty(text.Problems);
    }

    [Fact]
    public void AChangeMadeElsewhereIsFollowedUnlessSomethingIsBeingTyped()
    {
        var (session, text) = Open();
        var tree = new ModelTreeViewModel(session);

        void Set(string to) => Assert.Equal(ParameterEdit.Applied, tree.Commit(tree.Parameters.Single(p => p.Name == "ion/massToCharge"), to));

        Set("600");
        Assert.True(text.Follow());
        Assert.Contains("600", text.Text, StringComparison.Ordinal);

        text.Type(text.Text + "\n");
        Set("700");

        Assert.False(text.Follow());
        Assert.False(text.Keep());
        Assert.True(text.Wrong);
        Assert.Contains("700", session.Journal.Content, StringComparison.Ordinal);

        // Asked for again it is done, and the other change is an undo away.
        Assert.True(text.Keep());
        Assert.DoesNotContain("700", session.Journal.Content, StringComparison.Ordinal);
        session.Undo();
        Assert.Contains("700", session.Journal.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void LeavingWithTypingNotKeptIsAskedTwice()
    {
        var (_, text) = Open();

        Assert.True(text.MayLeave("closing the window"));

        text.Type(text.Text + " ");

        Assert.False(text.MayLeave("closing the window"));
        Assert.Contains("closing the window", text.Status, StringComparison.Ordinal);
        Assert.True(text.MayLeave("closing the window"));

        // More typing is more to lose.
        text.Type(text.Text + " ");
        Assert.False(text.MayLeave("closing the window"));
    }

    [Fact]
    public void TheCursorIsExplainedAndWordsAreFound()
    {
        var (_, text) = Open();
        var first = text.Next("POTENTIAL", 0)!;
        var second = text.Next("potential", first.Start + first.Length)!;

        Assert.True(second.Start > first.Start);
        Assert.Equal("potential", text.Text.Substring(second.Start, second.Length), ignoreCase: true);
        Assert.Equal(first, text.Next("potential", text.Text.Length));
        Assert.Null(text.Next("quadrupolar octupole", 0));

        text.Look(text.Text.IndexOf("massToCharge", StringComparison.Ordinal));

        Assert.Equal("/ion/massToCharge", text.Help!.Path);
        Assert.Contains(text.Fields, f => f.StartsWith("unit: text", StringComparison.Ordinal));
    }
}
