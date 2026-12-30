namespace Telekinesis.Abstractions;

/// <summary>
/// One thing that happened on screen. An app tells the text only where it was opened: a private name or value comes as
/// its length, a secret one as nothing at all but <see cref="Secret"/>.
/// </summary>
/// <param name="Kind">"appeared", "gone" or "changed".</param>
/// <param name="What">For "changed": which of name, value and enabled.</param>
public sealed record RecordedEvent(
    long Seq, DateTimeOffset At, string Kind, ElementRef Element, string Role, IReadOnlyList<string>? What = null,
    string? Name = null, int? NameLength = null, string? Value = null, int? ValueLength = null, bool? Enabled = null, bool? Secret = null);

/// <param name="Next">The place to ask from the next time. Opaque.</param>
/// <param name="Missed">The record does not reach back to the place asked for (too much happened, or the app was
/// started again): read the screen instead of trusting this list to be whole.</param>
/// <param name="Settled">Nothing more happened for the quiet time asked for.</param>
public sealed record EventPage(string Next, bool Missed, bool Settled, IReadOnlyList<RecordedEvent> Events);

/// <summary>
/// Optional backend capability: a numbered record of what happened, kept while nobody asks, so that what comes and goes
/// between two looks is not lost. Same opt-in pattern as <see cref="IVisualFeedbackBackend"/>.
/// </summary>
public interface IEventRecordBackend
{
    /// <summary>What happened after <paramref name="since"/>; null asks only where the record is now. With a
    /// <paramref name="wait"/> it answers once something happened and nothing followed for <paramref name="quiet"/>, or when the time is over.</summary>
    Task<EventPage> EventsSinceAsync(string? since, TimeSpan wait, TimeSpan quiet, CancellationToken ct = default);
}
