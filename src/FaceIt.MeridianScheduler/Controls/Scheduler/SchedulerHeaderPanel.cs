using System;
using System.Windows;
using System.Windows.Controls;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerHeaderPanel : Panel
    {
        private const double MinGap = 10.0;

        protected override Size MeasureOverride(Size availableSize)
        {
            double maxHeight = 0;
            double totalDesiredWidth = 0;
            
            if (InternalChildren.Count == 0) return new Size(0, 0);

            // 1. Measure everything with Infinity to know true desired size (unconstrained)
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                totalDesiredWidth += child.DesiredSize.Width;
                maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
            }

            // 2. Logic Check
            // Assumption: Child 0 is Title, Child 1 is Subtitle
            UIElement title = InternalChildren[0];
            UIElement subtitle = InternalChildren.Count > 1 ? InternalChildren[1] : null;

            double titleW = title.DesiredSize.Width;
            double subW = subtitle != null ? subtitle.DesiredSize.Width : 0;
            double finalWidth = 0;
            
            // Should hide if they would touch or overlap, enforcing a gap.
            // If subW is 0 (empty subtitle), gap doesn't matter.
            double requiredWidth = titleW + subW + (subW > 0 ? MinGap : 0);

            if (requiredWidth > availableSize.Width)
            {
                // COLLISION: Subtitle drops. Title gets full available width.
                // CRITICAL: Re-measure Title with constraint so TextTrimming logic is activated (DesiredSize updates).
                title.Measure(new Size(availableSize.Width, availableSize.Height));
                
                // If subtitle exists, measure it zero to collapse it
                subtitle?.Measure(new Size(0, 0));

                finalWidth = availableSize.Width;
                maxHeight = Math.Max(title.DesiredSize.Height, maxHeight);
            }
            else
            {
                // NO COLLISION: Both fit.
                finalWidth = titleW + subW + (subW > 0 ? MinGap : 0);
            }

            return new Size(finalWidth, maxHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (InternalChildren.Count == 0) return finalSize;

            UIElement title = InternalChildren[0];
            UIElement subtitle = InternalChildren.Count > 1 ? InternalChildren[1] : null;

            // Use DesiredSize which is now accurate from MeasureOverride
            double titleW = title.DesiredSize.Width;
            double subW = (subtitle != null && subtitle.DesiredSize.Width > 0) ? subtitle.DesiredSize.Width : 0;
            
            double requiredWidth = titleW + subW + (subW > 0 ? MinGap : 0);

            // CRITICAL: Check collision again with finalSize. 
            // MeasureOverride might have been called with Infinity (Unconstrained), 
            // so DesiredSize + DesiredSize might exceed finalSize width now.
            if (requiredWidth > finalSize.Width)
            {
                // Force Hide Subtitle
                subtitle?.Arrange(new Rect(0, 0, 0, 0));
                title.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            }
            else
            {
                // No Layout Collision
                // If subW is 0 (collapsed during measure), Title gets full width.
                title.Arrange(new Rect(0, 0, finalSize.Width - subW, finalSize.Height));
            
                if (subtitle != null && subW > 0)
                {
                    subtitle.Arrange(new Rect(finalSize.Width - subW, 0, subW, finalSize.Height));
                }
            }

            return finalSize;
        }
    }
}
