using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class ScriptSection
{
    private ScriptSection()
    {
        Title = null!;
        Narration = null!;
        VisualDirection = null!;
    }

    internal ScriptSection(Guid scriptId, int order, string title, string narration, string visualDirection)
    {
        Id = Guid.NewGuid();
        ScriptId = scriptId;
        Order = DomainGuard.Positive(order, nameof(order));
        Title = DomainGuard.RequiredText(title, nameof(title), 256);
        Narration = DomainGuard.RequiredText(narration, nameof(narration), 16_384);
        VisualDirection = DomainGuard.RequiredText(visualDirection, nameof(visualDirection), 4096);
    }

    public Guid Id { get; private set; }
    public Guid ScriptId { get; private set; }
    public int Order { get; private set; }
    public string Title { get; private set; }
    public string Narration { get; private set; }
    public string VisualDirection { get; private set; }
}

public sealed record ScriptSectionDraft(int Order, string Title, string Narration, string VisualDirection);
