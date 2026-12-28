using MomentumGroves.Mobile.Views.Nutrition;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace MomentumGroves.Mobile.Views;

/// <summary>Scans a single retail barcode using the live camera preview.</summary>
public partial class FoodScannerPage : ContentPage
{
    private readonly CameraBarcodeReaderView _reader;
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Window? _host;
    private int _revision;

    public Task<bool> Result => _result.Task;
    public string? Barcode { get; private set; }

    /// <summary>Builds the modal barcode preview and its positioning instructions.</summary>
    public FoodScannerPage()
    {
        Title = "Scan barcode";
        SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        _reader = new CameraBarcodeReaderView
        {
            Options = new BarcodeReaderOptions
                { Formats = BarcodeFormats.OneDimensional, AutoRotate = true, Multiple = false },
            IsDetecting = true
        };
        var instruction = NutritionControls.Text("Hold the barcode in front of the camera");
        instruction.HorizontalTextAlignment = TextAlignment.Center;
        var controls = new VerticalStackLayout { Padding = 12, Children = { instruction } };
        var grid = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        controls.ZIndex = 1;
        controls.SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        grid.Add(new Grid { IsClippedToBounds = true, Children = { _reader } });
        grid.Add(controls, 0, 1);
        Content = grid;
    }

    /// <summary>Attaches camera events only for the lifetime of this modal.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _host = Window;
        if (_host != null)
        {
            _host.Stopped += Suspend;
            _host.Resumed += Resume;
        }

        _reader.BarcodesDetected += OnBarcodesDetected;
    }

    /// <summary>Invalidates queued detections while CameraX suspends with the activity.</summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The lifecycle event.</param>
    private void Suspend(object? sender, EventArgs args)
    {
        _revision++;
        _reader.IsDetecting = false;
    }

    /// <summary>Resumes barcode detection only while the modal awaits a result.</summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The lifecycle event.</param>
    private void Resume(object? sender, EventArgs args)
    {
        _reader.IsDetecting = !_result.Task.IsCompleted;
    }

    /// <summary>Publishes the first live barcode on the UI thread.</summary>
    /// <param name="sender">The shared camera.</param>
    /// <param name="args">The detected barcode candidates.</param>
    private void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs args)
    {
        var revision = _revision;
        var value = args.Results.FirstOrDefault()?.Value;
        if (!string.IsNullOrWhiteSpace(value))
        {
            MainThread.BeginInvokeOnMainThread(() => AcceptBarcode(value, revision));
        }
    }

    /// <summary>Stops recognition before handing the result back to the form.</summary>
    /// <param name="value">The decoded barcode.</param>
    /// <param name="revision">The active preview generation.</param>
    private void AcceptBarcode(string value, int revision)
    {
        if (revision != _revision || _result.Task.IsCompleted || !_reader.IsDetecting)
        {
            return;
        }

        _reader.IsDetecting = false;
        Barcode = value;
        _result.TrySetResult(true);
    }

    /// <summary>Invalidates pending reads and releases the preview when the modal closes.</summary>
    protected override void OnDisappearing()
    {
        _revision++;
        _result.TrySetResult(false);
        if (_host != null)
        {
            _host.Stopped -= Suspend;
            _host.Resumed -= Resume;
        }

        _reader.IsDetecting = false;
        _reader.BarcodesDetected -= OnBarcodesDetected;
        ReleasePreview();
        base.OnDisappearing();
    }
}
