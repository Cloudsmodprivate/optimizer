using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CloudModz.App.ViewModels;
using CloudModz.Core.Models;

namespace CloudModz.App.Views;

public partial class CoolingView : UserControl
{
    private int _dragIndex = -1;

    public CoolingView()
    {
        InitializeComponent();
    }

    private CoolingViewModel? ViewModel => DataContext as CoolingViewModel;

    private void OnCurveMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is null) return;

        var position = e.GetPosition(CurveCanvas);
        var index = FindNearest(position);
        if (index < 0)
        {
            ViewModel.AddPoint(ToTemperature(position.X), ToPercent(position.Y));
            index = FindNearest(position);
        }

        _dragIndex = index;
        CurveCanvas.CaptureMouse();
    }

    private void OnCurveMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragIndex < 0 || ViewModel is null) return;

        var position = e.GetPosition(CurveCanvas);
        var temperature = ToTemperature(position.X);
        var percent = ToPercent(position.Y);
        ViewModel.UpdatePoint(_dragIndex, temperature, percent);

        // La normalización puede reordenar: se vuelve a localizar el punto por temperatura.
        _dragIndex = ViewModel.CurvePoints
            .Select((point, index) => (point, index))
            .OrderBy(item => Math.Abs(item.point.TemperatureC - temperature))
            .Select(item => item.index)
            .FirstOrDefault(-1);
    }

    private void OnCurveMouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragIndex = -1;
        CurveCanvas.ReleaseMouseCapture();
    }

    private void OnCurveRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is null) return;

        var index = FindNearest(e.GetPosition(CurveCanvas));
        if (index >= 0) ViewModel.RemovePoint(index);
    }

    private int FindNearest(Point position)
    {
        if (ViewModel is null) return -1;

        var nearest = -1;
        var distance = 18.0;
        for (var i = 0; i < ViewModel.CurvePoints.Count; i++)
        {
            var point = ViewModel.CurvePoints[i];
            var dx = CoolingViewModel.GraphX(point.TemperatureC) - position.X;
            var dy = CoolingViewModel.GraphY(point.Percent) - position.Y;
            var current = Math.Sqrt(dx * dx + dy * dy);
            if (current > distance) continue;

            distance = current;
            nearest = i;
        }

        return nearest;
    }

    private static int ToTemperature(double x) =>
        (int)Math.Round(FanCurve.MinTemperatureC + Math.Clamp(x, 0, CoolingViewModel.GraphWidth) / CoolingViewModel.GraphWidth * 75.0);

    private static int ToPercent(double y) =>
        (int)Math.Round(FanCurve.MinPercent + (1 - Math.Clamp(y, 0, CoolingViewModel.GraphHeight) / CoolingViewModel.GraphHeight) * 80.0);
}
