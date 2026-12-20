using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using TutorBot.Data;
using TutorBot.Helpers;
using TutorBot.Models;

namespace TutorBot.Services;

public class CalendarService
{
    private readonly ITelegramBotClient _bot;
    private readonly UiService _ui;
    private readonly SessionStore _store;
    private readonly string _connectionString;
    private readonly long _adminId;

    public CalendarService(ITelegramBotClient bot, UiService ui, SessionStore store, string connectionString, long adminId)
    {
        _bot = bot;
        _ui = ui;
        _store = store;
        _connectionString = connectionString;
        _adminId = adminId;
    }

    public async Task ShowCalendarAsync(long chatId, int year, int month, string stepType, CancellationToken ct)
    {
        var baseDate = new DateTime(year, month, 1);
        var now = DateTime.Now;
        var minMonth = new DateTime(now.Year, now.Month, 1);
        var maxMonth = minMonth.AddMonths(1);

        if (baseDate < minMonth) baseDate = minMonth;
        if (baseDate > maxMonth) baseDate = maxMonth;

        await using var db = new BotDbContext(_connectionString);
        var templates = await db.ScheduleTemplates.ToListAsync(ct);
        var lessons = await db.Lessons.Where(l => l.Status == "Scheduled").ToListAsync(ct);
        var pendingApps = await db.Applications.Where(a => a.Status == "Pending").ToListAsync(ct);

        var daysInMonth = DateTime.DaysInMonth(baseDate.Year, baseDate.Month);
        var availableDays = new List<int>();

        for (int d = 1; d <= daysInMonth; d++)
        {
            var date = new DateTime(baseDate.Year, baseDate.Month, d);
            if (date.Date < now.Date) continue;

            var slots = BotHelpers.GetAvailableSlotsForDate(date, templates, lessons, pendingApps, now);
            if (slots.Count > 0)
                availableDays.Add(d);
        }

        var rows = new List<InlineKeyboardButton[]>();
        var currentRow = new List<InlineKeyboardButton>();

        foreach (var d in availableDays)
        {
            var dt = new DateTime(baseDate.Year, baseDate.Month, d);
            currentRow.Add(InlineKeyboardButton.WithCallbackData(
                $"{d} ({BotHelpers.GetWeekdayShortRu(dt.DayOfWeek)})",
                $"cal_day_{dt:yyyyMMdd}_{stepType}"));

            if (currentRow.Count == 5)
            {
                rows.Add(currentRow.ToArray());
                currentRow.Clear();
            }
        }
        if (currentRow.Count > 0) rows.Add(currentRow.ToArray());

        var navRow = new List<InlineKeyboardButton>();
        if (baseDate > minMonth)
        {
            var prev = baseDate.AddMonths(-1);
            navRow.Add(InlineKeyboardButton.WithCallbackData("⬅️ Пред. месяц", $"cal_month_{prev.Year}_{prev.Month}_{stepType}"));
        }
        if (baseDate < maxMonth)
        {
            var next = baseDate.AddMonths(1);
            navRow.Add(InlineKeyboardButton.WithCallbackData("➡️ След. месяц", $"cal_month_{next.Year}_{next.Month}_{stepType}"));
        }
        if (navRow.Count > 0) rows.Add(navRow.ToArray());

        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("📅 Слоты на эту неделю", $"cal_week_{stepType}") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🕒 Мне никакое время не подходит", $"cal_no_slot_{stepType}") });

        if (stepType.StartsWith("manual_"))
        {
            var studentId = stepType.Replace("manual_", "");
            rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", $"student_view_{studentId}") });
        }
        else
        {
            rows.Add(new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") });
        }

        var monthName = baseDate.ToString("MMMM yyyy", new System.Globalization.CultureInfo("ru-RU"));
        var text = availableDays.Count > 0
            ? $"📅 Выбери дату для записи ({monthName}):"
            : $"📅 В этом месяце ({monthName}) свободных дат нет. Выбери другой месяц или слоты на неделю:";

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task ShowDaySlotsAsync(long chatId, DateTime date, string stepType, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var templates = await db.ScheduleTemplates.ToListAsync(ct);
        var lessons = await db.Lessons.Where(l => l.Status == "Scheduled").ToListAsync(ct);
        var pendingApps = await db.Applications.Where(a => a.Status == "Pending").ToListAsync(ct);

        var slots = BotHelpers.GetAvailableSlotsForDate(date, templates, lessons, pendingApps, DateTime.Now);

        if (slots.Count == 0)
        {
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К календарю", $"cal_month_{date.Year}_{date.Month}_{stepType}") },
                new[] { InlineKeyboardButton.WithCallbackData("🕒 Мне никакое время не подходит", $"cal_no_slot_{stepType}") }
            });
            await _ui.SendScreenAsync(chatId, "На этот день свободного времени нет, выбери другой.", kb, ct);
            return;
        }

        var rows = new List<InlineKeyboardButton[]>();
        var row = new List<InlineKeyboardButton>();
        foreach (var slot in slots)
        {
            row.Add(InlineKeyboardButton.WithCallbackData(
                BotHelpers.FormatTime(slot),
                $"cal_slot_{slot:yyyyMMddHHmm}_{stepType}"));

            if (row.Count == 3)
            {
                rows.Add(row.ToArray());
                row.Clear();
            }
        }
        if (row.Count > 0) rows.Add(row.ToArray());

        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К календарю", $"cal_month_{date.Year}_{date.Month}_{stepType}") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🕒 Мне никакое время не подходит", $"cal_no_slot_{stepType}") });

        await _ui.SendScreenAsync(
            chatId,
            $"📅 {BotHelpers.FormatDateRu(date)} ({BotHelpers.GetWeekdayRu(date.DayOfWeek)}) — выбери время:",
            new InlineKeyboardMarkup(rows), ct);
    }

    public async Task ShowWeekSlotsAsync(long chatId, string stepType, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var templates = await db.ScheduleTemplates.ToListAsync(ct);
        var lessons = await db.Lessons.Where(l => l.Status == "Scheduled").ToListAsync(ct);
        var pendingApps = await db.Applications.Where(a => a.Status == "Pending").ToListAsync(ct);

        var now = DateTime.Now;
        var rows = new List<InlineKeyboardButton[]>();
        var found = 0;

        for (int i = 0; i < 7; i++)
        {
            var date = now.Date.AddDays(i);
            var slots = BotHelpers.GetAvailableSlotsForDate(date, templates, lessons, pendingApps, now);
            foreach (var slot in slots)
            {
                found++;
                rows.Add(new[]
                {
                    InlineKeyboardButton.WithCallbackData(
                        $"{BotHelpers.FormatDateRu(slot)} ({BotHelpers.GetWeekdayShortRu(slot.DayOfWeek)}) {BotHelpers.FormatTime(slot)}",
                        $"cal_slot_{slot:yyyyMMddHHmm}_{stepType}")
                });
            }
        }

        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К календарю", $"cal_month_{now.Year}_{now.Month}_{stepType}") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🕒 Мне никакое время не подходит", $"cal_no_slot_{stepType}") });

        var text = found > 0
            ? "📅 Свободные слоты на ближайшие 7 дней:"
            : "📅 На ближайшие 7 дней свободных слотов нет.";

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task SelectSlotAsync(long chatId, long userId, DateTime dt, string stepType, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);

        if (BotHelpers.HasConflict(db, dt))
        {
            await _ui.SendScreenAsync(chatId, "❌ Это время уже занято. Выбери другое.", null, ct);
            await ShowCalendarAsync(chatId, dt.Year, dt.Month, stepType, ct);
            return;
        }

        // Админ записывает вручную добавленного/любого ученика из свободных слотов
        if (stepType.StartsWith("manual_"))
        {
            var studentId = int.Parse(stepType.Replace("manual_", ""));
            var st = await db.Students.FindAsync(new object[] { studentId }, ct);
            if (st == null)
            {
                await _ui.SendScreenAsync(chatId, "⚠️ Ученик не найден.", null, ct);
                return;
            }

            var lesson = new Lesson
            {
                StudentId = st.Id,
                TgId = st.TgId,
                StudentName = st.Name,
                DateTime = dt,
                Subject = st.Subject,
                Price = st.Price,
                IsTrial = false,
                Status = "Scheduled",
                ReminderSent = false,
                CreatedAt = DateTime.Now
            };
            db.Lessons.Add(lesson);
            await db.SaveChangesAsync(ct);

            if (st.TgId != 0)
            {
                await _ui.SendPushAsync(st.TgId,
                    $"📅 Преподаватель записал вас на урок: {BotHelpers.FormatDateRu(dt)} в {BotHelpers.FormatTime(dt)} ({BotHelpers.GetWeekdayRu(dt.DayOfWeek)}).",
                    null, ct);
            }

            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К карточке ученика", $"student_view_{st.Id}") },
                new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
            });
            await _ui.SendScreenAsync(chatId,
                $"✅ Ученик {st.Name} записан на {BotHelpers.FormatDateRu(dt)} в {BotHelpers.FormatTime(dt)} ({BotHelpers.GetWeekdayRu(dt.DayOfWeek)}).",
                kb, ct);
            return;
        }

        // Ученик записывается на пробный или следующий урок (создаётся заявка)
        Application app;
        if (stepType == "trial")
        {
            if (!_store.TrialSessions.TryGetValue(userId, out var s) || s.Step != Step.ChoosingSlot)
            {
                await _ui.SendScreenAsync(chatId, "⚠️ Сессия устарела. Открой меню заново.", null, ct);
                return;
            }

            app = new Application
            {
                TgId = userId,
                Name = s.Name,
                Grade = s.Grade,
                Subject = s.Subject,
                Price = s.Price,
                Level = s.Level,
                Bio = s.Bio,
                RequestedDateTime = dt,
                IsTrial = true,
                Status = "Pending",
                CreatedAt = DateTime.Now
            };
            _store.TrialSessions.Remove(userId);
        }
        else
        {
            var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == userId, ct);
            if (st == null)
            {
                await _ui.SendScreenAsync(chatId, "⚠️ Ученик не найден. Открой меню заново.", null, ct);
                return;
            }

            app = new Application
            {
                TgId = userId,
                Name = st.Name,
                Grade = st.Grade,
                Subject = st.Subject,
                Price = st.Price,
                Level = st.Level,
                Bio = st.Bio,
                RequestedDateTime = dt,
                IsTrial = false,
                Status = "Pending",
                CreatedAt = DateTime.Now
            };
        }

        db.Applications.Add(app);
        await db.SaveChangesAsync(ct);

        var studentKb = await _ui.GetStudentMenuAsync(userId);
        await _ui.SendScreenAsync(chatId,
            $"⏳ Заявка №{app.Id} отправлена на {BotHelpers.FormatDateRu(dt)} в {BotHelpers.FormatTime(dt)} ({BotHelpers.GetWeekdayRu(dt.DayOfWeek)}). Ожидай подтверждения преподавателя.",
            studentKb, ct);

        var typeLabel = app.IsTrial ? "пробный урок" : "следующий урок";
        var adminText =
            $"🆕 Заявка №{app.Id} на {typeLabel}!\n\n" +
            $"👤 Имя: {app.Name}\n" +
            $"🎓 Класс: {app.Grade}\n" +
            $"📚 Предмет: {app.Subject}\n" +
            $"💰 Стоимость: {app.Price} ₽{(app.IsTrial ? " (пробный — бесплатно)" : "")}\n" +
            $"📊 Уровень: {app.Level}\n" +
            $"📝 О себе: {app.Bio}\n" +
            $"🕒 Время: {BotHelpers.FormatDateRu(dt)} в {BotHelpers.FormatTime(dt)} ({BotHelpers.GetWeekdayRu(dt.DayOfWeek)})\n" +
            $"🆔 TG ID: {app.TgId}";

        var adminKb = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData("✅ Подтвердить", $"app_approve_{app.Id}"),
                InlineKeyboardButton.WithCallbackData("❌ Отклонить", $"app_reject_{app.Id}")
            },
            new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
        });

        await _ui.SendPushAsync(_adminId, adminText, adminKb, ct);
    }
}