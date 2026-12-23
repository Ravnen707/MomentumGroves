using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.ViewModels;

/// <summary>Remembers a programme independently of weekly completion and weight changes.</summary>
public class TrainingProgrammeSelection
{
    private string _preference = "";
    public IReadOnlyList<Programme> Items { get; private set; } = [];
    public Programme? Selected { get; private set; }

    /// <summary>Restores the saved ID from the current provider or selects the first available programme.</summary>
    /// <param name="groups">The latest confirmed programme groups in provider order.</param>
    /// <param name="scope">The current project or paired PC.</param>
    public void Refresh(IEnumerable<TrainingGroup> groups, string scope)
    {
        _preference = $"training.selectedProgramme.{scope}";
        var saved = Preferences.Default.Get(_preference, "");
        Items = groups.SelectMany(group => group.Programmes).ToArray();
        Selected = Items.FirstOrDefault(item => item.Id == saved) ?? Items.FirstOrDefault();
        if (Selected != null && Selected.Id != saved)
        {
            Preferences.Default.Set(_preference, Selected.Id);
        }
    }

    /// <summary>Remembers the user's choice by stable ID across renames and reordering.</summary>
    /// <param name="index">The selected row in the current dropdown.</param>
    public void Select(int index)
    {
        Selected = Items[index];
        Preferences.Default.Set(_preference, Selected.Id);
    }
}
