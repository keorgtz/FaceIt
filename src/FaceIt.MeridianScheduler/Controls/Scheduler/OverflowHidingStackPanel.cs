using System;
using System.Windows;
using System.Windows.Controls;

namespace MeridianUI.Controls.Scheduler
{
    public class OverflowHidingStackPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            double currentX = 0;
            double maxHeight = 0;

            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                double childWidth = child.DesiredSize.Width;

                if (currentX + childWidth > availableSize.Width)
                {
                    child.Measure(new Size(0, 0)); // Effectively collapse
                }
                else
                {
                    currentX += childWidth;
                    maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
                }
            }

            return new Size(currentX, maxHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double currentX = 0;

            foreach (UIElement child in InternalChildren)
            {
                if (child.DesiredSize.Width == 0 && child.DesiredSize.Height == 0)
                {
                    child.Arrange(new Rect(0, 0, 0, 0));
                    continue;
                }

                if (currentX + child.DesiredSize.Width <= finalSize.Width)
                {
                    child.Arrange(new Rect(currentX, 0, child.DesiredSize.Width, finalSize.Height));
                    currentX += child.DesiredSize.Width;
                }
                else
                {
                    child.Arrange(new Rect(0, 0, 0, 0));
                }
            }

            return finalSize;
        }
    }
}
