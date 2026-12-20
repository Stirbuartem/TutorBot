namespace TutorBot.Models;

public enum Step
{
    None,
    Name,
    Grade,
    Subject,
    Level,
    Bio,
    ChoosingSlot
}

public enum AdminState
{
    None,
    AddTemplateTime,
    AddStudentName,
    AddStudentGrade,
    AddStudentSubject,
    AddStudentBio,
    AddStudentConfirmPrice,
    AddCustomPrice,
    EditLessonTime,
    EditStudentName,
    EditStudentPrice,
    EditStudentLevel,
    EditStudentBio,
    BindStudentTgId,
    ManualBookTime,
    EditManualLessonTime
}

public class TrialSession
{
    public Step Step { get; set; } = Step.None;
    public string Name { get; set; } = "";
    public string Grade { get; set; } = "";
    public string Subject { get; set; } = "";
    public int Price { get; set; }
    public string Level { get; set; } = "";
    public string Bio { get; set; } = "";
    public bool IsNextLesson { get; set; } = false;
}

public class AdminTemp
{
    public AdminState State { get; set; } = AdminState.None;
    public DayOfWeek DayOfWeek { get; set; }
    public int StudentId { get; set; }
    public int LessonId { get; set; }
    public string Name { get; set; } = "";
    public string Grade { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Bio { get; set; } = "";
    public int Price { get; set; }
}

public class SessionStore
{
    public Dictionary<long, TrialSession> TrialSessions { get; } = new();
    public Dictionary<long, AdminTemp> AdminTemps { get; } = new();

    // Для автоочистки сообщений в чате
    private readonly Dictionary<long, List<int>> _trackedMessages = new();

    public void TrackMessage(long chatId, int messageId)
    {
        if (!_trackedMessages.TryGetValue(chatId, out var list))
        {
            list = new List<int>();
            _trackedMessages[chatId] = list;
        }
        if (!list.Contains(messageId))
            list.Add(messageId);
    }

    public List<int> PopTrackedMessages(long chatId)
    {
        if (_trackedMessages.TryGetValue(chatId, out var list))
        {
            _trackedMessages.Remove(chatId);
            return list;
        }
        return new List<int>();
    }
}