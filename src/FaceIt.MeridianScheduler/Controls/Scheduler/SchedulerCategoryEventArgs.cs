using System;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerCategoryEventArgs : EventArgs
    {
        public SchedulerCategory Category { get; }

        public SchedulerCategoryEventArgs(SchedulerCategory category)
        {
            Category = category;
        }
    }
}
