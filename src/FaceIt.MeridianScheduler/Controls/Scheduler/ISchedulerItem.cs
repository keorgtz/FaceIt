using System.ComponentModel;

namespace MeridianUI.Controls.Scheduler
{
    public interface ISchedulerItem : INotifyPropertyChanged
    {
        string Id { get; }
        string CategoryId { get; set; }
        DateTime StartDate { get; set; }
        DateTime EndDate { get; set; }
        string Title { get; set; }
        string Subtitle { get; set; }
        string BackgroundColor { get; set; }
        string ForegroundColor { get; set; }
        string SubtitleColor { get; set; }
        string AccentColor { get; set; }
        System.Collections.IEnumerable SubItems { get; }
        object Tag { get; set; }
        string ItemUniqueId { get; set; }
        string ItemUniqueTable { get; set; }
    }
}
