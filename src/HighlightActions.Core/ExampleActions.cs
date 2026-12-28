namespace HighlightActions.Core;

public sealed record ExampleAction(string Name, string Description, string Prompt);

/// <summary>Actions to start from. The website lists the same ones.</summary>
public static class ExampleActions
{
    public static readonly IReadOnlyList<ExampleAction> All =
    [
        new("Make it concise", "Shortens wordy text and keeps the facts.",
            "Shorten the text by about a third. Cut filler and repetition, and write short, complete sentences in a natural tone. Keep every fact, name, number and date, and keep the language. Return only the rewritten text."),
        new("Make it professional", "Makes an angry or casual message polite.",
            "Rewrite the text in a polite, professional tone. Keep the meaning, the facts and the language, and keep it about the same length. Return only the rewritten text."),
        new("Explain it simply", "Explains technical or legal text in plain words.",
            "Explain the text in plain words for someone who does not know the subject. Use at most five short sentences. Return only the explanation."),
        new("Turn into a task list", "Finds the tasks in notes or an email.",
            "List every task in the text as a Markdown checklist, one task per line, starting with \"- [ ]\". Start each task with a verb. If the text gives a person or a due date, add them in parentheses at the end of the line. Do not add tasks that are not in the text. Return only the list."),
        new("Draft a reply", "Answers a message and marks what you need to fill in.",
            "Write a short, friendly reply to this message. Answer only what the message lets you answer, and put [brackets] around anything I need to fill in. Return only the reply."),
        new("Translate to English", "Translates text to English.",
            "Translate the text to English. Write it the way a native speaker would, including times and dates. Keep names, amounts and line breaks as they are. Return only the translation."),
        new("Explain this error", "Says what an error message means and what to check.",
            "Explain this error message or log in plain words. Say what most likely caused it, then list up to three things to check, most likely first. Say so if the text is not enough to tell."),
        new("Make a table", "Puts facts from a paragraph into a Markdown table.",
            "Turn the text into a Markdown table with a header row. Use only facts from the text, and leave a cell empty if the text does not give a value. Return only the table."),
    ];
}
