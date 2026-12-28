using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

partial class DiaryEditorPage
{
    private partial class IntakeForm
    {
        private readonly VerticalStackLayout _cards = new() { Spacing = 9 };
        private readonly Label _count = Text("", true);
        private readonly MealSummary _total = new(NutritionLayout.Heading("Meal total"));

        /// <summary>Places the shared meal details and live totals below the ordered cards.</summary>
        private void BuildMeal()
        {
            _count.HorizontalTextAlignment = TextAlignment.End;
            _name.Placeholder = "Meal name";
            SemanticProperties.SetDescription(_name, "Meal name");
            _notes.Placeholder = "Add a note…";
            _form.Children.Add(NutritionLayout.Row(NutritionLayout.Heading("Added to meal"), _count));
            _form.Children.Add(_cards);
            _form.Children.Add(NutritionLayout.Section("Meal details", NutritionLayout.Input("Meal name", _name),
                NutritionLayout.Input("Notes (optional)", _notes)));
            _form.Children.Add(NutritionLayout.Surface(_total, highlight: true, padding: 12));
            RefreshMeal();
        }

        /// <summary>Freezes the draft during reconciliation while keeping review and cancel accessible.</summary>
        /// <param name="enabled">Whether the current registration accepts edits.</param>
        public void SetMealEnabled(bool enabled)
        {
            if (_page._library != null)
            {
                _cards.IsEnabled = _name.IsEnabled = _notes.IsEnabled = enabled;
            }
        }

        /// <summary>Appends a card without replacing earlier inputs or a user-supplied meal name.</summary>
        /// <param name="item">The selected source and its independent portion state.</param>
        public void AddItem(MealItemViewModel item)
        {
            var card = new MealItemCard(item, RefreshMeal);
            var surface = NutritionLayout.Surface(card, padding: 12);
            card.Removed += () =>
            {
                _page._meal.Remove(item);
                _cards.Children.Remove(surface);
                RefreshMeal();
            };
            _page._meal.Add(item);
            _cards.Children.Add(surface);
            if (string.IsNullOrWhiteSpace(_name.Text))
            {
                _name.Text = item.Name;
            }

            RefreshMeal();
        }

        /// <summary>Replaces stale feedback and totals after any card change.</summary>
        private void RefreshMeal()
        {
            var meal = _page._meal;
            _count.Text = meal.Count == 1 ? "1 item" : $"{meal.Count} items";
            _total.Show(meal.Totals());
            SetStatus(_status, "");
        }
    }
}
