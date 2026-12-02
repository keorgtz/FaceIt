using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MeridianUI.Controls.Scheduler
{
    public class SimpleSchedulerItem : ISchedulerItem, INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString();
        public string Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        private string _title;
        private DateTime _startDate;
        private DateTime _endDate;
        private string _categoryId;
        private string _description;

        public string Title
        {
            get => _title;
            set { _title = value; OnPropertyChanged(); }
        }

        public DateTime StartDate
        {
            get => _startDate;
            set { _startDate = value; OnPropertyChanged(); }
        }

        public DateTime EndDate
        {
            get => _endDate;
            set { _endDate = value; OnPropertyChanged(); }
        }

        public string CategoryId
        {
            get => _categoryId;
            set { _categoryId = value; OnPropertyChanged(); }
        }

        public string Description
        {
            get => _description;
            set { _description = value; OnPropertyChanged(); }
        }

        private string _subtitle;
        public string Subtitle
        {
            get => _subtitle;
            set { _subtitle = value; OnPropertyChanged(); }
        }

        private string _backgroundColor = "Purple";
        public string BackgroundColor
        {
            get => _backgroundColor;
            set { _backgroundColor = value; OnPropertyChanged(); }
        }

        private string _foregroundColor = "White";
        public string ForegroundColor
        {
            get => _foregroundColor;
            set { _foregroundColor = value; OnPropertyChanged(); }
        }

        private string _subtitleColor = "White";
        public string SubtitleColor
        {
            get => _subtitleColor;
            set { _subtitleColor = value; OnPropertyChanged(); }
        }

        private string _accentColor = "Indigo";
        public string AccentColor
        {
            get => _accentColor;
            set { _accentColor = value; OnPropertyChanged(); }
        }

        private System.Collections.IEnumerable _subItems;
        public System.Collections.IEnumerable SubItems
        {
            get => _subItems;
            set { _subItems = value; OnPropertyChanged(); }
        }

        private object _tag;
        public object Tag
        {
            get => _tag;
            set { _tag = value; OnPropertyChanged(); }
        }

        private string _itemUniqueId;
        public string ItemUniqueId
        {
            get => _itemUniqueId;
            set { _itemUniqueId = value; OnPropertyChanged(); }
        }

        private string _itemUniqueTable;
        public string ItemUniqueTable
        {
            get => _itemUniqueTable;
            set { _itemUniqueTable = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
