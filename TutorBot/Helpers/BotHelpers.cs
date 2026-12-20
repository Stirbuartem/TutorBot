using System.Globalization;
using System.Text.RegularExpressions;
using TutorBot.Data;
using TutorBot.Models;

namespace TutorBot.Helpers;

public static class BotHelpers
{
    // БОЕВОЙ РЕЖИМ: пробный урок 60 минут, напоминание за 30 минут.
    public const bool TestTrialOneMinute = false;

    public const string PriceListText =
        "💰 СТОИМОСТЬ ЗАНЯТИЙ (60 МИНУТ):\n\n" +
        "• 1–4 классы — 500 ₽.\n" +
        "• 5–6 классы — 650 ₽.\n" +
        "• 7–8 классы — 750 ₽.\n" +
        "• 9 класс — 1 000 ₽.\n\n" +
        "🎁 ПЕРВОЕ ЗАНЯТИЕ — БЕСПЛАТНО!";

    public static int GetPrice(string grade)
    {
        if (!int.TryParse(grade, out var g)) return 0;
        return g switch
        {
            >= 1 and <= 4 => 500,
            >= 5 and <= 6 => 650,
            >= 7 and <= 8 => 750,
            9 => 1000,
            _ => 0
        };
    }

    public static bool IsValidName(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var trimmed = input.Trim();
        if (trimmed.Length < 2) return false;
        return trimmed.All(c => char.IsLetter(c) || c == ' ' || c == '-');
    }

    public static bool TryParseTemplateTime(string? input, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        if (!Regex.IsMatch(s, @"^([01]?\d|2[0-3]):[0-5]\d$")) return false;
        return TimeSpan.TryParseExact(s, new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out time);
    }

    public static bool TryParseAdminDateTime(string? input, out DateTime dt)
    {
        dt = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        return DateTime.TryParseExact(
            s,
            new[] { "dd.MM.yyyy HH:mm", "d.M.yyyy H:mm", "dd.MM.yyyy H:mm", "d.M.yyyy HH:mm" },
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out dt);
    }

    public static string FormatDateRu(DateTime dt) => dt.ToString("dd.MM.yyyy");
    public static string FormatTime(DateTime dt) => dt.ToString("HH:mm");

    public static string GetWeekdayRu(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "понедельник",
        DayOfWeek.Tuesday => "вторник",
        DayOfWeek.Wednesday => "среда",
        DayOfWeek.Thursday => "четверг",
        DayOfWeek.Friday => "пятница",
        DayOfWeek.Saturday => "суббота",
        DayOfWeek.Sunday => "воскресенье",
        _ => ""
    };

    public static string GetWeekdayAccusativeRu(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "в понедельник",
        DayOfWeek.Tuesday => "во вторник",
        DayOfWeek.Wednesday => "в среду",
        DayOfWeek.Thursday => "в четверг",
        DayOfWeek.Friday => "в пятницу",
        DayOfWeek.Saturday => "в субботу",
        DayOfWeek.Sunday => "в воскресенье",
        _ => ""
    };

    public static string GetWeekdayShortRu(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "Пн",
        DayOfWeek.Tuesday => "Вт",
        DayOfWeek.Wednesday => "Ср",
        DayOfWeek.Thursday => "Чт",
        DayOfWeek.Friday => "Пт",
        DayOfWeek.Saturday => "Сб",
        DayOfWeek.Sunday => "Вс",
        _ => ""
    };

    public static string TranslateStatus(string status) => status switch
    {
        "Pending" => "Ожидает",
        "Approved" => "Подтверждена",
        "Rejected" => "Отклонена",
        _ => status
    };

    public static string TranslateLessonStatus(string status) => status switch
    {
        "Scheduled" => "Запланирован",
        "Completed" => "Проведён",
        "Cancelled" => "Отменён",
        _ => status
    };

    public static bool HasConflict(BotDbContext db, DateTime start, int? excludeLessonId = null, int? excludeAppId = null)
    {
        var lessons = db.Lessons.Where(l => l.Status == "Scheduled").ToList();
        foreach (var l in lessons)
        {
            if (l.Id == excludeLessonId) continue;
            var durationMinutes = (TestTrialOneMinute && l.IsTrial) ? 1 : 60;
            if (Math.Abs((l.DateTime - start).TotalMinutes) < durationMinutes)
                return true;
        }

        var apps = db.Applications.Where(a => a.Status == "Pending").ToList();
        foreach (var a in apps)
        {
            if (a.Id == excludeAppId) continue;
            var durationMinutes = (TestTrialOneMinute && a.IsTrial) ? 1 : 60;
            if (Math.Abs((a.RequestedDateTime - start).TotalMinutes) < durationMinutes)
                return true;
        }

        return false;
    }

    public static List<DateTime> GetAvailableSlotsForDate(
        DateTime date,
        List<ScheduleTemplate> templates,
        List<Lesson> lessons,
        List<Application> pendingApps,
        DateTime now)
    {
        var result = new List<DateTime>();
        var dayTemplates = templates.Where(t => t.DayOfWeek == date.DayOfWeek).OrderBy(t => t.TimeOfDay).ToList();

        foreach (var t in dayTemplates)
        {
            var slot = date.Date + t.TimeOfDay;
            if (slot <= now) continue;

            bool conflict = false;

            foreach (var l in lessons)
            {
                var durationMinutes = (TestTrialOneMinute && l.IsTrial) ? 1 : 60;
                if (Math.Abs((l.DateTime - slot).TotalMinutes) < durationMinutes)
                {
                    conflict = true;
                    break;
                }
            }

            if (!conflict)
            {
                foreach (var a in pendingApps)
                {
                    var durationMinutes = (TestTrialOneMinute && a.IsTrial) ? 1 : 60;
                    if (Math.Abs((a.RequestedDateTime - slot).TotalMinutes) < durationMinutes)
                    {
                        conflict = true;
                        break;
                    }
                }
            }

            if (!conflict)
                result.Add(slot);
        }

        return result;
    }

    public static string GetBookingConfirmText(string typeLabel, DateTime dt)
    {
        return $"✅ Вы успешно записались на {typeLabel} урок {FormatDateRu(dt)} на {FormatTime(dt)} {GetWeekdayAccusativeRu(dt.DayOfWeek)}, вам придет уведомление за пол часа до начала урока";
    }
}