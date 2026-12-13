using ProxyOne.Core.Models;

namespace ProxyOne.Core.Proxy;

public static class TimeScheduleEngine
{
    public static bool IsAllowed(TimeScheduleRule? rule, DateTime now)
    {
        if (rule is null)
        {
            return true;
        }

        var day = rule.GetDay(now.DayOfWeek);
        if (!day.Enabled)
        {
            return false;
        }

        var time = now.TimeOfDay;
        if (day.End >= day.Start)
        {
            return time >= day.Start && time <= day.End;
        }

        // Overnight window
        return time >= day.Start || time <= day.End;
    }
}
