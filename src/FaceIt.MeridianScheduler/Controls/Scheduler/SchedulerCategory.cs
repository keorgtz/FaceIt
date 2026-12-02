using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerCategory : INotifyPropertyChanged
    {
        private string _id;
        private string _name;
        private string? _subtitle;
        private bool _isExpanded = true;
        private ObservableCollection<SchedulerCategory> _subCategories;

        public SchedulerCategory()
        {
            _subCategories = new ObservableCollection<SchedulerCategory>();
            _id = Guid.NewGuid().ToString();
            _name = "New Category";
        }

        public string Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); }
        }

        /// <summary>Texto opcional bajo el nombre (p. ej. tipo de habitación).</summary>
        public string? Subtitle
        {
            get => _subtitle;
            set { _subtitle = value; OnPropertyChanged(); }
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set { _isExpanded = value; OnPropertyChanged(); }
        }

        public ObservableCollection<SchedulerCategory> Children
        {
            get => _subCategories;
            set { _subCategories = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
