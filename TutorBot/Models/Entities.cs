namespace TutorBot.Models;

public class Application
{
    public int Id { get; set; }
    public long TgId { get; set; }
    public string Name { get; set; } = "";
    public string Grade { get; set; } = "";
    public string Subject { get; set; } = "";
    public int Price { get; set; }
    public string Level { get; set; } = "";
    public string Bio { get; set; } = "";
    public DateTime RequestedDateTime { get; set; }
    public bool IsTrial { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; }
}

public class Student
{
    public int Id { get; set; }
    public long TgId { get; set; }
    public string Name { get; set; } = "";
    public string Grade { get; set; } = "";
    public string Subject { get; set; } = "";
    public int Price { get; set; }
    public string Level { get; set; } = "Не указано";
    public string Bio { get; set; } = "";
    public bool TrialUsed { get; set; }
    public bool TrialConducted { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
}

public class ScheduleTemplate
{
    public int Id { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeSpan TimeOfDay { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Lesson
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public long TgId { get; set; }
    public string StudentName { get; set; } = "";
    public DateTime DateTime { get; set; }
    public string Subject { get; set; } = "";
    public int Price { get; set; }
    public bool IsTrial { get; set; }
    public string Status { get; set; } = "Scheduled";
    public bool ReminderSent { get; set; }
    public bool StartNotified { get; set; }
    public bool EndNotified { get; set; }
    public DateTime CreatedAt { get; set; }
}