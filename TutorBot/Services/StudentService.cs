using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using TutorBot.Data;
using TutorBot.Helpers;
using TutorBot.Models;

namespace TutorBot.Services;

public class StudentService
{
    private readonly ITelegramBotClient _bot;
    private readonly UiService _ui;
    private readonly CalendarService _calendar;
    private readonly SessionStore _store;
    private readonly string _connectionString;
    private readonly long _adminId;

    public StudentService(ITelegramBotClient bot, UiService ui, CalendarService calendar, SessionStore store, string connectionString, long adminId)
    {
        _bot = bot;
        _ui = ui;
        _calendar = calendar;
        _store = store;
        _connectionString = connectionString;
        _adminId = adminId;
    }

    public async Task ShowPricesAsync(long chatId, CancellationToken ct)
    {
        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") }
        });
        await _ui.SendScreenAsync(chatId, BotHelpers.PriceListText, kb, ct);
    }

    public async Task ShowHelpAsync(long chatId, CancellationToken ct)
    {
        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") }
        });
        await _ui.SendScreenAsync(chatId,
            "❓ Помощь:\n\nНажми «🎁 Пробный урок», чтобы записаться на бесплатное первое занятие.\nВ разделе «📅 Мои занятия» ты можешь посмотреть и отменить будущие уроки.\nЕсли возникли вопросы — напиши администратору: @mantaaio3",
            kb, ct);
    }

    public async Task StartTrialAsync(long chatId, long userId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == userId, ct);
        if (st != null && st.TrialUsed)
        {
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") }
            });
            await _ui.SendScreenAsync(chatId,
                "🎁 Вы уже использовали бесплатный пробный урок. Записаться на следующий урок можно после проведения пробного занятия.",
                kb, ct);
            return;
        }

        _store.TrialSessions[userId] = new TrialSession { Step = Step.Name, IsNextLesson = false };
        var cancelKb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
        });
        await _ui.SendScreenAsync(chatId,
            "📝 Отлично! Давай заполним анкету.\n\nШаг 1: Как тебя зовут? (только буквы)",
            cancelKb, ct);
    }

    public async Task StartNextLessonAsync(long chatId, long userId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == userId, ct);
        if (st == null || !st.TrialConducted)
        {
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") }
            });
            await _ui.SendScreenAsync(chatId,
                "⚠️ Записаться на следующий урок можно после того, как преподаватель отметит пробный урок проведённым.",
                kb, ct);
            return;
        }

        var hasPending = await db.Applications.AnyAsync(a => a.TgId == userId && a.Status == "Pending", ct);
        if (hasPending)
        {
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") }
            });
            await _ui.SendScreenAsync(chatId,
                "⏳ У вас уже есть заявка на рассмотрении. Дождитесь подтверждения преподавателя.",
                kb, ct);
            return;
        }

        await _calendar.ShowCalendarAsync(chatId, DateTime.Now.Year, DateTime.Now.Month, "next", ct);
    }

    public async Task<bool> HandleTrialCallbackAsync(long chatId, long userId, string data, CancellationToken ct)
    {
        if (!_store.TrialSessions.TryGetValue(userId, out var s))
            return false;

        if (data.StartsWith("grade_") && s.Step == Step.Grade)
        {
            s.Grade = data.Replace("grade_", "");
            s.Price = BotHelpers.GetPrice(s.Grade);
            int.TryParse(s.Grade, out var g);

            if (g <= 6)
            {
                s.Subject = "Математика";
                s.Step = Step.Level;
                var lvlKb = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData("С нуля", "lvl_С нуля"), InlineKeyboardButton.WithCallbackData("Средний", "lvl_Средний") },
                    new[] { InlineKeyboardButton.WithCallbackData("Уверенный", "lvl_Уверенный"), InlineKeyboardButton.WithCallbackData("Сложно сказать", "lvl_Сложно сказать") },
                    new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
                });
                await _ui.SendScreenAsync(chatId,
                    $"📚 Предмет: Математика\n💰 Стоимость занятия для {s.Grade} класса: {s.Price} ₽\n\nШаг 3 из 4: Какой сейчас уровень знаний?",
                    lvlKb, ct);
            }
            else
            {
                s.Step = Step.Subject;
                var kb = g == 9
                    ? new InlineKeyboardMarkup(new[]
                    {
                        new[] { InlineKeyboardButton.WithCallbackData("Алгебра", "subj_Алгебра"), InlineKeyboardButton.WithCallbackData("Геометрия", "subj_Геометрия") },
                        new[] { InlineKeyboardButton.WithCallbackData("Подготовка к ОГЭ", "subj_Подготовка к ОГЭ") },
                        new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
                    })
                    : new InlineKeyboardMarkup(new[]
                    {
                        new[] { InlineKeyboardButton.WithCallbackData("Алгебра", "subj_Алгебра"), InlineKeyboardButton.WithCallbackData("Геометрия", "subj_Геометрия") },
                        new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
                    });
                await _ui.SendScreenAsync(chatId,
                    $"Шаг 3 из 5: Какой предмет?\n💰 Стоимость занятия для {s.Grade} класса: {s.Price} ₽",
                    kb, ct);
            }
            return true;
        }

        if (data.StartsWith("subj_") && s.Step == Step.Subject)
        {
            s.Subject = data.Replace("subj_", "");
            s.Step = Step.Level;
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("С нуля", "lvl_С нуля"), InlineKeyboardButton.WithCallbackData("Средний", "lvl_Средний") },
                new[] { InlineKeyboardButton.WithCallbackData("Уверенный", "lvl_Уверенный"), InlineKeyboardButton.WithCallbackData("Сложно сказать", "lvl_Сложно сказать") },
                new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
            });
            await _ui.SendScreenAsync(chatId, "Шаг 4 из 5: Какой сейчас уровень знаний?", kb, ct);
            return true;
        }

        if (data.StartsWith("lvl_") && s.Step == Step.Level)
        {
            s.Level = data.Replace("lvl_", "");
            s.Step = Step.Bio;
            int.TryParse(s.Grade, out var gradeNum);
            var totalSteps = gradeNum <= 6 ? 4 : 5;
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⏭ Пропустить", "skip_bio") },
                new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
            });
            await _ui.SendScreenAsync(chatId,
                $"Шаг {totalSteps} из {totalSteps}: Расскажи чуть-чуть о себе (цели, что даётся сложнее всего) или нажми «Пропустить»:",
                kb, ct);
            return true;
        }

        if (data == "skip_bio" && s.Step == Step.Bio)
        {
            s.Bio = "Не указано";
            s.Step = Step.ChoosingSlot;
            await _calendar.ShowCalendarAsync(chatId, DateTime.Now.Year, DateTime.Now.Month, "trial", ct);
            return true;
        }

        return false;
    }

    public async Task<bool> HandleTrialTextAsync(long chatId, long userId, string? text, CancellationToken ct)
    {
        if (!_store.TrialSessions.TryGetValue(userId, out var s))
            return false;

        if (s.Step == Step.Name)
        {
            if (!BotHelpers.IsValidName(text))
            {
                var kb = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
                });
                await _ui.SendScreenAsync(chatId,
                    "❌ Имя должно состоять только из букв (без цифр, смайликов и других символов).\n\nНапиши имя ещё раз:",
                    kb, ct);
                return true;
            }

            s.Name = text!.Trim();
            s.Step = Step.Grade;
            var kbGrades = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("1", "grade_1"), InlineKeyboardButton.WithCallbackData("2", "grade_2"), InlineKeyboardButton.WithCallbackData("3", "grade_3") },
                new[] { InlineKeyboardButton.WithCallbackData("4", "grade_4"), InlineKeyboardButton.WithCallbackData("5", "grade_5"), InlineKeyboardButton.WithCallbackData("6", "grade_6") },
                new[] { InlineKeyboardButton.WithCallbackData("7", "grade_7"), InlineKeyboardButton.WithCallbackData("8", "grade_8"), InlineKeyboardButton.WithCallbackData("9", "grade_9") },
                new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
            });
            await _ui.SendScreenAsync(chatId, "Шаг 2: В каком ты классе?", kbGrades, ct);
            return true;
        }

        if (s.Step == Step.Bio)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                var kb = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData("⏭ Пропустить", "skip_bio") },
                    new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", "cancel_to_menu") }
                });
                await _ui.SendScreenAsync(chatId, "Пожалуйста, напиши текстом о себе или нажми «Пропустить» 🙂", kb, ct);
                return true;
            }

            s.Bio = text.Trim();
            s.Step = Step.ChoosingSlot;
            await _calendar.ShowCalendarAsync(chatId, DateTime.Now.Year, DateTime.Now.Month, "trial", ct);
            return true;
        }

        return false;
    }

    public async Task ShowStudentLessonsAsync(long chatId, long userId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var now = DateTime.Now;
        var lessons = await db.Lessons
            .Where(l => l.TgId == userId && l.Status == "Scheduled" && l.DateTime >= now)
            .OrderBy(l => l.DateTime)
            .ToListAsync(ct);

        var pendingApps = await db.Applications
            .Where(a => a.TgId == userId && a.Status == "Pending")
            .OrderBy(a => a.RequestedDateTime)
            .ToListAsync(ct);

        var lines = new List<string>();
        if (pendingApps.Count > 0)
        {
            lines.Add("⏳ Заявки на рассмотрении:");
            foreach (var a in pendingApps)
                lines.Add($"— {BotHelpers.FormatDateRu(a.RequestedDateTime)} в {BotHelpers.FormatTime(a.RequestedDateTime)} ({BotHelpers.GetWeekdayRu(a.RequestedDateTime.DayOfWeek)})");
        }

        if (lessons.Count > 0)
        {
            lines.Add("📅 Будущие занятия:");
            foreach (var l in lessons)
                lines.Add($"— {BotHelpers.FormatDateRu(l.DateTime)} в {BotHelpers.FormatTime(l.DateTime)} ({BotHelpers.GetWeekdayRu(l.DateTime.DayOfWeek)}), {l.Subject}, {l.Price} ₽{(l.IsTrial ? " (пробный)" : "")}");
        }

        if (lines.Count == 0)
        {
            var kbEmpty = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") }
            });
            await _ui.SendScreenAsync(chatId, "📅 У тебя пока нет будущих занятий.", kbEmpty, ct);
            return;
        }

        var rows = new List<InlineKeyboardButton[]>();
        foreach (var a in pendingApps)
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"❌ Отменить заявку {BotHelpers.FormatDateRu(a.RequestedDateTime)} {BotHelpers.FormatTime(a.RequestedDateTime)}",
                    $"student_cancel_app_{a.Id}")
            });
        }
        foreach (var l in lessons)
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"❌ Отменить урок {BotHelpers.FormatDateRu(l.DateTime)} {BotHelpers.FormatTime(l.DateTime)}",
                    $"student_cancel_lesson_{l.Id}")
            });
        }
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "back_student_menu") });

        await _ui.SendScreenAsync(chatId, string.Join("\n", lines), new InlineKeyboardMarkup(rows), ct);
    }

    public async Task CancelLessonAsync(long chatId, long userId, int lessonId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var lesson = await db.Lessons.FindAsync(new object[] { lessonId }, ct);
        if (lesson == null || lesson.TgId != userId || lesson.Status != "Scheduled" || lesson.DateTime <= DateTime.Now)
        {
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К занятиям", "student_lessons") }
            });
            await _ui.SendScreenAsync(chatId, "⚠️ Не удалось отменить урок.", kb, ct);
            return;
        }

        lesson.Status = "Cancelled";
        if (lesson.IsTrial)
        {
            var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == userId, ct);
            if (st != null)
            {
                st.TrialUsed = false;
                st.TrialConducted = false;
            }
        }
        await db.SaveChangesAsync(ct);

        var menuKb = await _ui.GetStudentMenuAsync(userId);
        await _ui.SendScreenAsync(chatId,
            $"❌ Урок на {BotHelpers.FormatDateRu(lesson.DateTime)} в {BotHelpers.FormatTime(lesson.DateTime)} отменён.",
            menuKb, ct);

        var adminKb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
        });
        await _ui.SendPushAsync(_adminId,
            $"❌ Ученик {lesson.StudentName} отменил урок на {BotHelpers.FormatDateRu(lesson.DateTime)} в {BotHelpers.FormatTime(lesson.DateTime)}.",
            adminKb, ct);
    }

    public async Task CancelApplicationAsync(long chatId, long userId, int appId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var app = await db.Applications.FindAsync(new object[] { appId }, ct);
        if (app != null && app.TgId == userId && app.Status == "Pending")
        {
            app.Status = "Rejected";
            await db.SaveChangesAsync(ct);

            var menuKb = await _ui.GetStudentMenuAsync(userId);
            await _ui.SendScreenAsync(chatId, "❌ Заявка отменена.", menuKb, ct);

            var adminKb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
            });
            await _ui.SendPushAsync(_adminId, $"❌ Ученик {app.Name} отменил заявку №{app.Id}.", adminKb, ct);
        }
    }

    public async Task BindTelegramAsync(long chatId, long userId, int studentId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null)
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Ученик для привязки не найден.", null, ct);
            return;
        }

        st.TgId = userId;
        var lessons = await db.Lessons.Where(l => l.StudentId == st.Id).ToListAsync(ct);
        foreach (var l in lessons)
            l.TgId = userId;

        await db.SaveChangesAsync(ct);

        var menuKb = await _ui.GetStudentMenuAsync(userId);
        await _ui.SendScreenAsync(chatId,
            $"✅ Твой Telegram успешно привязан к профилю ученика: {st.Name} ({st.Grade} класс, {st.Subject}).\nТеперь сюда будут приходить напоминания и уведомления.",
            menuKb, ct);

        var adminKb = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData("👤 Карточка ученика", $"student_view_{st.Id}"),
                InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu")
            }
        });
        await _ui.SendPushAsync(_adminId,
            $"🔗 Ученик {st.Name} привязал свой Telegram (ID: {userId}).",
            adminKb, ct);
    }
}