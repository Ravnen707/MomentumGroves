using System.Windows;

namespace MomentumGroves.BatchManager.Views;

public partial class Confirmation : Window
{
    /// <summary>
    /// Inherits the active application palette and keeps the safe response focused.
    /// </summary>
    internal Confirmation(Window owner, string title, string question, string action)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        Question.Text = question;
        Accept.Content = action;
    }

    /// <summary>
    /// Returns approval only when the user explicitly activates the affirmative button.
    /// </summary>
    private void Confirm(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
