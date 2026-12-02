using System.Windows.Media;

namespace MeridianUI.Controls.Scheduler
{
    public interface ISchedulerSubItem
    {
        object Icon { get; set; }
        string Text { get; set; }
        string BackgroundColor { get; set; }
        string ForegroundColor { get; set; }
    }

    public class SchedulerSubItem : ISchedulerSubItem
    {
        public object Icon { get; set; }
        public string Text { get; set; }
        public string BackgroundColor { get; set; } = "#DDDDDD";
        public string ForegroundColor { get; set; } = "Black";
    }
}
