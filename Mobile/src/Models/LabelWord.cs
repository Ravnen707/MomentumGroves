namespace MomentumGroves.Mobile.Models;

/// <summary>A recognized word and its preview coordinates in pixels.</summary>
public record LabelWord(int Left, int Right, int CenterY, int Height, string Text);
