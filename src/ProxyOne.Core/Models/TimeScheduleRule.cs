namespace ProxyOne.Core.Models;

public sealed class DayTimeRange
{
    public bool Enabled { get; set; } = true;
    public TimeSpan Start { get; set; } = TimeSpan.Zero;
    public TimeSpan End { get; set; } = new(23, 59, 59);
}

public sealed class TimeScheduleRule
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DayTimeRange Sunday { get; set; } = new();
    public DayTimeRange Monday { get; set; } = new();
    public DayTimeRange Tuesday { get; set; } = new();
    public DayTimeRange Wednesday { get; set; } = new();
    public DayTimeRange Thursday { get; set; } = new();
    public DayTimeRange Friday { get; set; } = new();
    public DayTimeRange Saturday { get; set; } = new();

    public DayTimeRange GetDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => Sunday,
        DayOfWeek.Monday => Monday,
        DayOfWeek.Tuesday => Tuesday,
        DayOfWeek.Wednesday => Wednesday,
        DayOfWeek.Thursday => Thursday,
        DayOfWeek.Friday => Friday,
        _ => Saturday
    };
}
