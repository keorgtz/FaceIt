using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerItemControl : ContentControl
    {
        static SchedulerItemControl()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(SchedulerItemControl), new FrameworkPropertyMetadata(typeof(SchedulerItemControl)));
        }

        // We can add properties for visual state here (IsSelected, etc.)
        
        public static readonly DependencyProperty CornerRadiusProperty =
            DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(SchedulerItemControl), new PropertyMetadata(new CornerRadius(4)));

        public CornerRadius CornerRadius
        {
            get => (CornerRadius)GetValue(CornerRadiusProperty);
            set => SetValue(CornerRadiusProperty, value);
        }
    }
}
