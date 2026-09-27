namespace AutoCast.Web.Models;

/// <summary>
/// A version of a production's research, projected from the persisted <c>ResearchDocument</c>
/// aggregate (TASK-CONTENT-03) for the research-viewer page.
/// </summary>
public sealed class ResearchDocumentModel
{
    /// <summary>The research document's identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The 1-based version number of this research document.</summary>
    public int VersionNumber { get; set; }

    /// <summary>The document's status (<c>Draft</c>, <c>Ready</c>, or <c>Insufficient</c>).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The overall research summary.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Every source this research document draws from.</summary>
    public List<ResearchSourceModel> Sources { get; set; } = [];

    /// <summary>Every factual claim, each tracing back to one or more <see cref="Sources"/>.</summary>
    public List<ResearchClaimModel> Claims { get; set; } = [];

    /// <summary>Counterarguments or caveats surfaced during research.</summary>
    public List<string> Counterarguments { get; set; } = [];

    /// <summary>When this research document was created.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>A single research source, projected from the persisted <c>ResearchSource</c> entity.</summary>
public sealed class ResearchSourceModel
{
    /// <summary>The source's identifier, referenced by <see cref="ResearchClaimModel.SourceIds"/>.</summary>
    public Guid Id { get; set; }

    /// <summary>The source's absolute URL.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>The source's title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The source's publisher.</summary>
    public string Publisher { get; set; } = string.Empty;

    /// <summary>The source's publication date, when known.</summary>
    public DateOnly? PublishedOn { get; set; }

    /// <summary>The source's author, when known.</summary>
    public string? Author { get; set; }

    /// <summary>When this source was retrieved.</summary>
    public DateTime RetrievedAtUtc { get; set; }

    /// <summary>The facts this source supplies.</summary>
    public List<string> Facts { get; set; } = [];

    /// <summary>The statistics this source supplies.</summary>
    public List<string> Statistics { get; set; } = [];

    /// <summary>The quotes this source supplies.</summary>
    public List<string> Quotes { get; set; } = [];
}

/// <summary>A single research claim, projected from the persisted <c>ResearchClaim</c> entity.</summary>
public sealed class ResearchClaimModel
{
    /// <summary>The claim's identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The claim's text.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The identifiers of the sources (see <see cref="ResearchSourceModel.Id"/>) this claim traces back to.</summary>
    public List<Guid> SourceIds { get; set; } = [];
}

/// <summary>
/// A version of a production's script, projected from the persisted <c>Script</c> aggregate
/// (TASK-CONTENT-06) for the script review/edit page.
/// </summary>
public sealed class ScriptVersionModel
{
    /// <summary>The script's identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The 1-based version number of this script.</summary>
    public int VersionNumber { get; set; }

    /// <summary>The script's status (<c>Draft</c> or <c>Ready</c>).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The opening hook.</summary>
    public string Hook { get; set; } = string.Empty;

    /// <summary>The introduction.</summary>
    public string Intro { get; set; } = string.Empty;

    /// <summary>The ordered narration sections.</summary>
    public List<ScriptSectionSummary> Sections { get; set; } = [];

    /// <summary>The conclusion.</summary>
    public string Conclusion { get; set; } = string.Empty;

    /// <summary>The call to action.</summary>
    public string CallToAction { get; set; } = string.Empty;

    /// <summary>When this script version was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Every review recorded against this script version, most recent first.</summary>
    public List<ScriptReviewModel> Reviews { get; set; } = [];
}

/// <summary>A single narrated script section, projected from the persisted <c>ScriptSection</c> entity.</summary>
public sealed class ScriptSectionSummary
{
    /// <summary>The section's identifier, referenced by <see cref="ReviewFindingModel.ScriptSectionId"/>.</summary>
    public Guid Id { get; set; }

    /// <summary>The section's 1-based order.</summary>
    public int Order { get; set; }

    /// <summary>The section's heading.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The section's narration text.</summary>
    public string Narration { get; set; } = string.Empty;

    /// <summary>The section's visual-direction cue.</summary>
    public string VisualDirection { get; set; } = string.Empty;
}

/// <summary>A recorded script review pass, projected from the persisted <c>ScriptReview</c> entity.</summary>
public sealed class ScriptReviewModel
{
    /// <summary>The 1-based review pass number for this script version.</summary>
    public int ReviewNumber { get; set; }

    /// <summary>The review's disposition (<c>Pass</c>, <c>NeedsRevision</c>, <c>Reject</c>, or <c>Overridden</c>).</summary>
    public string Disposition { get; set; } = string.Empty;

    /// <summary>The reviewer (a provider name for an automated review, or a human reviewer's identity).</summary>
    public string Reviewer { get; set; } = string.Empty;

    /// <summary>When this review was recorded.</summary>
    public DateTime ReviewedAtUtc { get; set; }

    /// <summary>Every finding raised by this review.</summary>
    public List<ReviewFindingModel> Findings { get; set; } = [];
}

/// <summary>A single review finding, projected from the persisted <c>ReviewFinding</c> entity.</summary>
public sealed class ReviewFindingModel
{
    /// <summary>The affected section's identifier, or <see langword="null"/> for a whole-script finding.</summary>
    public Guid? ScriptSectionId { get; set; }

    /// <summary>The finding's severity (<c>Low</c>, <c>Medium</c>, <c>High</c>, or <c>Critical</c>).</summary>
    public string Severity { get; set; } = string.Empty;

    /// <summary>The finding's disposition (<c>Open</c>, <c>Addressed</c>, or <c>Waived</c>).</summary>
    public string Disposition { get; set; } = string.Empty;

    /// <summary>The finding's description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>The finding's recommended correction, when one was given.</summary>
    public string? RecommendedCorrection { get; set; }
}

/// <summary>
/// The inputs for creating a new, additive script version by hand (TASK-CONTENT-06), mirroring
/// the same content shape <c>GenerateScriptJob</c> persists via <c>Production.AddScript</c>.
/// </summary>
public sealed class ScriptEditModel
{
    /// <summary>The opening hook.</summary>
    public string Hook { get; set; } = string.Empty;

    /// <summary>The introduction.</summary>
    public string Intro { get; set; } = string.Empty;

    /// <summary>The ordered narration sections.</summary>
    public List<ScriptSectionEditModel> Sections { get; set; } = [];

    /// <summary>The conclusion.</summary>
    public string Conclusion { get; set; } = string.Empty;

    /// <summary>The call to action.</summary>
    public string CallToAction { get; set; } = string.Empty;

    /// <summary>Builds an editable copy of an existing script version, ready to submit as the basis for a new one.</summary>
    public static ScriptEditModel FromVersion(ScriptVersionModel version) => new()
    {
        Hook = version.Hook,
        Intro = version.Intro,
        Sections = version.Sections
            .OrderBy(section => section.Order)
            .Select(section => new ScriptSectionEditModel
            {
                Order = section.Order,
                Title = section.Title,
                Narration = section.Narration,
                VisualDirection = section.VisualDirection
            })
            .ToList(),
        Conclusion = version.Conclusion,
        CallToAction = version.CallToAction
    };
}

/// <summary>A single editable narration section within a <see cref="ScriptEditModel"/>.</summary>
public sealed class ScriptSectionEditModel
{
    /// <summary>The section's 1-based order.</summary>
    public int Order { get; set; }

    /// <summary>The section's heading.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The section's narration text.</summary>
    public string Narration { get; set; } = string.Empty;

    /// <summary>The section's visual-direction cue.</summary>
    public string VisualDirection { get; set; } = string.Empty;
}

/// <summary>
/// The outcome of creating a new script version from the UI, carrying a user-facing message for
/// the calling MudBlazor snackbar (TASK-CONTENT-06).
/// </summary>
/// <param name="Success">Whether the new version was created.</param>
/// <param name="Message">A human-readable, user-safe summary of the outcome.</param>
/// <param name="NewVersionNumber">The new script version's number, when creation succeeded.</param>
public sealed record ScriptRevisionResult(bool Success, string Message, int? NewVersionNumber = null);
