using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Views.Nutrition;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace MomentumGroves.Mobile.Views;

/// <summary>Shares one focused preview between automatic barcode detection and single-frame label capture.</summary>
public partial class FoodScannerPage : ContentPage
{
    private readonly CameraBarcodeReaderView _reader;
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Button _capture;
    private readonly Label _instruction;
    private readonly bool _barcode;
    private Window? _host;
    private int _revision;
    private bool _reading;
    private bool _suspended;

    public Task<bool> Result => _result.Task;
    public string? Barcode { get; private set; }
    public List<LabelColumn> Columns { get; private set; } = [];

    /// <summary>Builds a modal camera with the controls for the selected recognition mode.</summary>
    /// <param name="mode">The requested scanner.</param>
    public FoodScannerPage(FoodScan mode)
    {
        _barcode = mode == FoodScan.Barcode;
        Title = _barcode ? "Scan barcode" : "Scan Nutrition Field";
        SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        _reader = new CameraBarcodeReaderView
        {
            Options = new BarcodeReaderOptions
                { Formats = BarcodeFormats.OneDimensional, AutoRotate = true, Multiple = false },
            IsDetecting = _barcode
        };
        if (!_barcode)
        {
            _reader.HandlerChanged += ConfigurePreview;
        }

        _instruction = NutritionControls.Text(_barcode
            ? "Hold the barcode in front of the camera"
            : "Centre the upright table and headings. Hold still until the text is sharp.");
        _instruction.HorizontalTextAlignment = TextAlignment.Center;
        _capture = NutritionControls.Action("Read label", CaptureAsync, true);
        _capture.IsVisible = !_barcode;
        var controls = new VerticalStackLayout { Padding = 12, Spacing = 8, Children = { _instruction, _capture } };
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

        if (_barcode)
        {
            _reader.BarcodesDetected += OnBarcodesDetected;
        }
    }

    /// <summary>Invalidates queued detections while CameraX suspends with the activity.</summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The lifecycle event.</param>
    private void Suspend(object? sender, EventArgs args)
    {
        _revision++;
        _suspended = true;
        _reader.IsDetecting = false;
        _capture.IsEnabled = false;
    }

    /// <summary>Allows a new capture after returning to an unfinished modal.</summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The lifecycle event.</param>
    private void Resume(object? sender, EventArgs args)
    {
        _suspended = false;
        if (!_result.Task.IsCompleted)
        {
            _reader.IsDetecting = _barcode;
            _capture.IsEnabled = !_reading;
            _instruction.Text = _barcode
                ? "Hold the barcode in front of the camera"
                : "Frame the label and tap Read label again.";
        }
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

    /// <summary>Recognizes one frame and allows retry when the table cannot be separated safely.</summary>
    /// <returns>The current frame recognition task.</returns>
    private async Task CaptureAsync()
    {
        if (_reading || !_capture.IsEnabled || _result.Task.IsCompleted)
        {
            return;
        }

        var revision = _revision;
        _reading = true;
        _capture.IsEnabled = false;
        _instruction.Text = "Reading label…";
        try
        {
            var columns = await ReadFrameAsync();
            if (_revision != revision || _result.Task.IsCompleted)
            {
                return;
            }

            if (!columns.Any(column => column.HasValues))
            {
                _instruction.Text =
                    "Unclear table. Frame just one column with its heading and nutrient names, or go back to enter manually.";
                return;
            }

            Columns = columns;
            _result.TrySetResult(true);
        }
        catch (Exception)
        {
            if (_revision == revision)
            {
                _instruction.Text = "Could not read the label. Retry with good lighting or go back to enter manually.";
            }
        }
        finally
        {
            _reading = false;
            if (!_suspended && !_result.Task.IsCompleted)
            {
                _capture.IsEnabled = true;
            }
        }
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
        _reader.HandlerChanged -= ConfigurePreview;
        ReleasePreview();
        base.OnDisappearing();
    }
}
