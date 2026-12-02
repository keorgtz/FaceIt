using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;

namespace MeridianUI.Controls.Scheduler
{
    public partial class SchedulerItemEditor : Window, INotifyPropertyChanged
    {
        public SchedulerItemEditor()
        {
            InitializeComponent();
            DataContext = this;
            MouseLeftButtonDown += (s, e) => DragMove();
        }

        private string _titleText = "Edit Item";
        public string TitleText
        {
            get => _titleText;
            set { _titleText = value; OnPropertyChanged(); }
        }

        private ISchedulerItem _item;
        public ISchedulerItem Item
        {
            get => _item;
            set { _item = value; OnPropertyChanged(); }
        }

        private IEnumerable<SchedulerCategory> _categories;
        public IEnumerable<SchedulerCategory> Categories
        {
            get => _categories;
            set { _categories = value; OnPropertyChanged(); }
        }

        public bool Saved { get; private set; }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            Saved = true;
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) 
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
