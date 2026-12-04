using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Handles resumption of result pages for prepared actions.</summary>
internal static class BattleDrainResult
{
    /// <summary>Checks whether the completed action can reopen its result.</summary>
    /// <param name="context">Action retained by the runner.</param>
    /// <returns>Whether playback has already committed the action.</returns>
    internal static bool CanResume(ActionSequenceContext? context) =>
        context?.IsFinalRetaliation == true || context?.PreparedFinalHit is { IsCommitted: true };

    /// <summary>Starts the next deferred drain or wake event page.</summary>
    /// <param name="context">Prepared action.</param>
    /// <param name="drain">Previously shown healing page.</param>
    /// <param name="started">Whether the wake boundary was entered.</param>
    /// <param name="wake">Wake result retained across cancellation.</param>
    /// <returns>Page to show, or null when no event remains.</returns>
    internal static BattleActionResultPage? Next(ActionSequenceContext? context, ref BattleActionResultPage? drain, ref bool started, ref BattleActionResultPage? wake)
    {
        if (drain is null && context?.PreparedFinalHit?.ApplyDrainEvent() is { } page)
        {
            drain = page;
            return page;
        }

        if (started)
        {
            return null;
        }

        started = true;
        wake = context?.PreparedFinalHit?.BeginDrainWake();
        return wake;
    }

    /// <summary>Reopens the appropriate page without reapplying effects.</summary>
    /// <param name="page">Previously committed drain page, if any.</param>
    /// <param name="show">Event page presenter.</param>
    /// <param name="begin">Main result presenter.</param>
    internal static void Resume(BattleActionResultPage? page, Action<BattleActionResultPage> show, Action begin)
    {
        if (page is null)
        {
            begin();
        }
        else
        {
            show(page);
        }
    }
}
