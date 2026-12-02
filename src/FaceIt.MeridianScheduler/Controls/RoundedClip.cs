using System.Windows;
using System.Windows.Media;

namespace MeridianUI.Controls;

public static class RoundedClip
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(double), typeof(RoundedClip), new PropertyMetadata(0.0, OnRadiusChanged),
        value => value is double radius && double.IsFinite(radius) && radius >= 0);

    public static double GetRadius(DependencyObject element) => (double)element.GetValue(RadiusProperty);

    public static void SetRadius(DependencyObject element, double value) => element.SetValue(RadiusProperty, value);

    private static void OnRadiusChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not FrameworkElement element)
            return;

        element.SizeChanged -= OnSizeChanged;
        if ((double)args.NewValue == 0)
        {
            element.ClearValue(UIElement.ClipProperty);
            return;
        }

        element.SizeChanged += OnSizeChanged;
        UpdateClip(element, element.RenderSize);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs args) =>
        UpdateClip((FrameworkElement)sender, args.NewSize);

    private static void UpdateClip(FrameworkElement element, Size size)
    {
        var radius = Math.Min(GetRadius(element), Math.Min(size.Width, size.Height) / 2);
        var geometry = new RectangleGeometry(new Rect(size), radius, radius);
        geometry.Freeze();
        element.Clip = geometry;
    }
}
