using System;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerItemEventArgs : EventArgs
    {
        public ISchedulerItem Item { get; }

        public SchedulerItemEventArgs(ISchedulerItem item)
        {
            Item = item;
        }
    }
}
