namespace MomentumGroves.Mobile.ViewModels;

public class SectionNavigationViewModel
{
    public bool IsSelecting { get; private set; }

    /// <summary>Leaves each section at its root, including when its active tab is tapped again.</summary>
    /// <param name="current">The active section index.</param>
    /// <param name="target">The requested section index.</param>
    /// <param name="depth">The active stack depth including its root.</param>
    /// <param name="returnToRoot">Removes nested pages and confirms that navigation was not cancelled.</param>
    /// <param name="activate">Displays the requested section after the current stack is clear.</param>
    /// <returns>Completion of the selection or a skipped request while another selection is active.</returns>
    public async Task SelectAsync(int current, int target, int depth, Func<Task<bool>> returnToRoot, Action<int> activate)
    {
        if (IsSelecting || depth < 1)
        {
            return;
        }

        IsSelecting = true;
        try
        {
            if (depth > 1 && !await returnToRoot())
            {
                return;
            }

            if (current != target)
            {
                activate(target);
            }
        }
        finally
        {
            IsSelecting = false;
        }
    }
}
