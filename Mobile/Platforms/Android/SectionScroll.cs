using AndroidX.RecyclerView.Widget;

namespace MomentumGroves.Mobile.Views;

/// <summary>Restores the visible scroll position if Android recreates a section's native views.</summary>
public static class SectionScroll
{
    /// <summary>Remembers the outgoing page's scrollable content until its next appearance.</summary>
    /// <param name="page">The current section page before switching stacks.</param>
    public static void Remember(ContentPage page)
    {
        if (page.Content is not IVisualTreeElement content)
        {
            return;
        }

        var restorations = Capture(content).ToArray();
        if (restorations.Length == 0)
        {
            return;
        }

        EventHandler? restore = null;
        restore = (_, _) =>
        {
            page.Appearing -= restore;
            foreach (var action in restorations)
            {
                action();
            }
        };
        page.Appearing += restore;
    }

    /// <summary>Captures offsets at scroll boundaries without traversing recycled exercise or food cells.</summary>
    /// <param name="element">The visual subtree to inspect.</param>
    /// <returns>Actions scoped to the existing MAUI controls.</returns>
    private static IEnumerable<Action> Capture(IVisualTreeElement element)
    {
        if (element is ScrollView scroll)
        {
            var x = scroll.ScrollX;
            var y = scroll.ScrollY;
            if (x > 0 || y > 0)
            {
                yield return () => AfterLayout(scroll, async () => await scroll.ScrollToAsync(x, y, false));
            }

            yield break;
        }

        if (element is CollectionView list)
        {
            if (CaptureList(list) is { } restoreList)
            {
                yield return restoreList;
            }

            yield break;
        }

        foreach (var restore in element.GetVisualChildren().SelectMany(Capture))
        {
            yield return restore;
        }
    }

    /// <summary>Captures the first visible row and its offset relative to the list padding.</summary>
    /// <param name="list">The outgoing collection.</param>
    /// <returns>A deferred restoration, or null when no row is visible.</returns>
    private static Action? CaptureList(CollectionView list)
    {
        if (list.Handler?.PlatformView is not RecyclerView recycler ||
            recycler.GetLayoutManager() is not LinearLayoutManager manager)
        {
            return null;
        }

        var index = manager.FindFirstVisibleItemPosition();
        if (index < 0 || manager.FindViewByPosition(index) is not { } first)
        {
            return null;
        }

        var offset = manager.GetDecoratedTop(first) - recycler.PaddingTop;
        var source = list.ItemsSource;
        return () => AfterLayout(list, () => RestoreList(list, source, index, offset));
    }

    /// <summary>Restores a row only while its original collection and position remain available.</summary>
    /// <param name="list">The returning collection view.</param>
    /// <param name="source">The original items source.</param>
    /// <param name="index">The first visible row.</param>
    /// <param name="offset">The row's vertical offset in pixels.</param>
    private static void RestoreList(CollectionView list, System.Collections.IEnumerable? source, int index, int offset)
    {
        if (list.ItemsSource == source && list.Handler?.PlatformView is RecyclerView view &&
            view.GetLayoutManager() is LinearLayoutManager layout && index < layout.ItemCount)
        {
            layout.ScrollToPositionWithOffset(index, offset);
        }
    }

    /// <summary>Waits for the retained control to attach before posting its offset to the Android view.</summary>
    /// <param name="element">The retained control.</param>
    /// <param name="restore">The captured scroll operation.</param>
    private static void AfterLayout(VisualElement element, Action restore)
    {
        if (element.IsLoaded && element.Handler?.PlatformView is Android.Views.View view)
        {
            view.Post(restore);
            return;
        }

        EventHandler? loaded = null;
        loaded = (_, _) =>
        {
            element.Loaded -= loaded;
            if (element.Handler?.PlatformView is Android.Views.View attached)
            {
                attached.Post(restore);
            }
        };
        element.Loaded += loaded;
    }
}