namespace BarPos.Sinew.Runtime;

/// <summary>
/// Answers the questions a Sinew script asks with ask, confirm, choose and ask secret. Pass one in
/// <see cref="SinewOptions.UserInput"/>; without one, questions take their defaults as if there were no terminal.
/// </summary>
public interface IUserInput
{
    /// <summary>True when a person can answer. When false, questions take their defaults.</summary>
    bool IsInteractive { get; }

    /// <summary>Shows <paramref name="prompt"/> and returns the answer, or null when no more answers will come.</summary>
    string? Ask(string prompt);

    /// <summary>Like <see cref="Ask"/>, for ask secret: what is typed should not be shown.</summary>
    string? AskHidden(string prompt) => Ask(prompt);

    /// <summary>Shows a line, such as the list of choices or why an answer was not accepted.</summary>
    void Tell(string message);
}

/// <summary>Answers from a list, in order; useful for tests and for programs that already know the answers.</summary>
public sealed class ListedAnswers(IEnumerable<string> answers) : IUserInput
{
    private readonly Queue<string> _answers = new(answers);

    /// <inheritdoc/>
    public bool IsInteractive => true;

    /// <inheritdoc/>
    public string? Ask(string prompt) => _answers.Count == 0 ? null : _answers.Dequeue();

    /// <inheritdoc/>
    public void Tell(string message)
    {
    }
}

internal sealed class UserInputAdapter(IUserInput input) : global::Sinew.Engine.Input.UserInput
{
    public override bool IsInteractive => input.IsInteractive;

    public override string? Ask(string prompt) => input.Ask(prompt);

    public override string? AskHidden(string prompt) => input.AskHidden(prompt);

    public override void Tell(string message) => input.Tell(message);
}
