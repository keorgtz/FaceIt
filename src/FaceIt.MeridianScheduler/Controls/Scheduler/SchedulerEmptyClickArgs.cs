using System;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerEmptyClickArgs
    {
        public DateTime Date { get; }
        public string CategoryId { get; }

        public SchedulerEmptyClickArgs(DateTime date, string categoryId)
        {
            Date = date;
            CategoryId = categoryId;
        }
    }
}
