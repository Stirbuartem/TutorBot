using System.Globalization;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TutorBot.Helpers;
using TutorBot.Models;

namespace TutorBot.Services;

public class UpdateHandler
{
    private readonly ITelegramBotClient _bot;
    private readonly UiService _ui;
    private readonly CalendarService _calendar;
    private readonly StudentService _student;
    private readonly AdminService _admin;
    private readonly SessionStore _store;
    private readonly long _adminId;

    public UpdateHandler(
        ITelegramBotClient bot,
        UiService ui,
        CalendarService calendar,
        StudentService student,
        AdminService admin,
        SessionStore store,
        long adminId)
    {
        _bot = bot;
        _ui = ui;
        _calendar = calendar;
        _student = student;
        _admin = admin;
        _store = store;
        _adminId = adminId;
    }

    public async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken ct)
    {
        if (update.Type == UpdateType.CallbackQuery && update.CallbackQuery is { } cb)
        {
            await HandleCallbackAsync(cb, ct);
            return;
        }

        if (update.Type == UpdateType.Message && update.Message is { } message)
        {
            await HandleMessageAsync(message, ct);
            return;
        }
    }

    public Task HandleErrorAsync(ITelegramBotClient bot, Exception ex, CancellationToken ct)
    {
        Console.WriteLine($"ОШИБКА: {ex.Message}");
        return Task.CompletedTask;
    }

    private async Task HandleCallbackAsync(CallbackQuery cb, CancellationToken ct)
    {
        var userId = cb.From.Id;
        var chatId = cb.Message!.Chat.Id;
        var data = cb.Data ?? "";
        Console.WriteLine($"Кнопка [{data}] от {userId}");

        await _bot.AnswerCallbackQuery(cb.Id, cancellationToken: ct);

        await _ui.CleanChatAsync(chatId, cb.Message.MessageId, ct);

        // ---------- НАВИГАЦИЯ ----------
        if (data == "cancel_to_menu" || data == "back_student_menu" || data == "back_admin_menu")
        {
            await _ui.SendMainMenuAsync(chatId, userId, ct);
            return;
        }

        // ---------- УЧЕНИК ----------
        if (data == "student_trial") { await _student.StartTrialAsync(chatId, userId, ct); return; }
        if (data == "student_next_lesson") { await _student.StartNextLessonAsync(chatId, userId, ct); return; }
        if (data == "student_prices") { await _student.ShowPricesAsync(chatId, ct); return; }
        if (data == "help") { await _student.ShowHelpAsync(chatId, ct); return; }
        if (data == "student_lessons") { await _student.ShowStudentLessonsAsync(chatId, userId, ct); return; }

        if (data.StartsWith("student_cancel_lesson_"))
        {
            var id = int.Parse(data.Replace("student_cancel_lesson_", ""));
            await _student.CancelLessonAsync(chatId, userId, id, ct);
            return;
        }

        if (data.StartsWith("student_cancel_app_"))
        {
            var id = int.Parse(data.Replace("student_cancel_app_", ""));
            await _student.CancelApplicationAsync(chatId, userId, id, ct);
            return;
        }

        if (data.StartsWith("grade_") || data.StartsWith("subj_") || data.StartsWith("lvl_") || data == "skip_bio")
        {
            var handled = await _student.HandleTrialCallbackAsync(chatId, userId, data, ct);
            if (handled) return;
        }

        // ---------- КАЛЕНДАРЬ И СЛОТЫ ----------
        if (data.StartsWith("cal_month_"))
        {
            var parts = data.Split('_');
            var year = int.Parse(parts[2]);
            var month = int.Parse(parts[3]);
            var stepType = string.Join("_", parts.Skip(4));
            await _calendar.ShowCalendarAsync(chatId, year, month, stepType, ct);
            return;
        }

        if (data.StartsWith("cal_day_"))
        {
            var parts = data.Split('_');
            var dt = DateTime.ParseExact(parts[2], "yyyyMMdd", CultureInfo.InvariantCulture);
            var stepType = string.Join("_", parts.Skip(3));
            await _calendar.ShowDaySlotsAsync(chatId, dt, stepType, ct);
            return;
        }

        if (data.StartsWith("cal_week_"))
        {
            var stepType = data.Replace("cal_week_", "");
            await _calendar.ShowWeekSlotsAsync(chatId, stepType, ct);
            return;
        }

        if (data.StartsWith("cal_no_slot_"))
        {
            var stepType = data.Replace("cal_no_slot_", "");
            var backCallback = stepType.StartsWith("manual_")
                ? $"student_view_{stepType.Replace("manual_", "")}"
                : $"cal_month_{DateTime.Now.Year}_{DateTime.Now.Month}_{stepType}";

            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", backCallback) }
            });
            await _ui.SendScreenAsync(chatId,
                "🕒 Если ни одно время не подходит, пожалуйста, обратитесь к администратору: @mantaaio3",
                kb, ct);
            return;
        }

        if (data.StartsWith("cal_slot_"))
        {
            var parts = data.Split('_');
            var dt = DateTime.ParseExact(parts[2], "yyyyMMddHHmm", CultureInfo.InvariantCulture);
            var stepType = string.Join("_", parts.Skip(3));
            await _calendar.SelectSlotAsync(chatId, userId, dt, stepType, ct);
            return;
        }

        // ---------- АДМИН: ЗАЯВКИ ----------
        if (data == "admin_apps") { await _admin.ShowApplicationsAsync(chatId, ct); return; }
        if (data.StartsWith("app_view_")) { await _admin.ShowApplicationCardAsync(chatId, int.Parse(data.Replace("app_view_", "")), ct); return; }
        if (data.StartsWith("app_approve_")) { await _admin.ApproveApplicationAsync(chatId, int.Parse(data.Replace("app_approve_", "")), ct); return; }
        if (data.StartsWith("app_reject_")) { await _admin.RejectApplicationAsync(chatId, int.Parse(data.Replace("app_reject_", "")), ct); return; }

        // ---------- АДМИН: РАСПИСАНИЕ ----------
        if (data == "admin_schedule") { await _admin.ShowScheduleMenuAsync(chatId, ct); return; }
        if (data == "sched_templates") { await _admin.ShowTemplatesAsync(chatId, ct); return; }
        if (data == "sched_lessons") { await _admin.ShowAllLessonsAsync(chatId, ct); return; }
        if (data == "tpl_add") { await _admin.ShowTemplateAddDaysAsync(chatId, ct); return; }

        if (data.StartsWith("tpl_day_"))
        {
            if (!Enum.TryParse<DayOfWeek>(data.Replace("tpl_day_", ""), out var dow)) return;
            _store.AdminTemps[userId] = new AdminTemp { State = AdminState.AddTemplateTime, DayOfWeek = dow };
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К шаблонам", "sched_templates") }
            });
            await _ui.SendScreenAsync(chatId,
                $"Введи время для {BotHelpers.GetWeekdayRu(dow)} в формате ЧЧ:ММ (например, 16:15), двоеточие обязательно:",
                kb, ct);
            return;
        }

        if (data.StartsWith("tpl_del_")) { await _admin.DeleteTemplateAsync(chatId, int.Parse(data.Replace("tpl_del_", "")), ct); return; }
        if (data.StartsWith("lesson_view_")) { await _admin.ShowLessonCardAsync(chatId, int.Parse(data.Replace("lesson_view_", "")), ct); return; }
        if (data.StartsWith("lesson_complete_")) { await _admin.CompleteLessonAsync(chatId, int.Parse(data.Replace("lesson_complete_", "")), ct); return; }
        if (data.StartsWith("lesson_cancel_")) { await _admin.CancelLessonAsync(chatId, int.Parse(data.Replace("lesson_cancel_", "")), ct); return; }

        if (data.StartsWith("lesson_edit_time_"))
        {
            var lessonId = int.Parse(data.Replace("lesson_edit_time_", ""));
            _store.AdminTemps[userId] = new AdminTemp { State = AdminState.EditLessonTime, LessonId = lessonId };
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К уроку", $"lesson_view_{lessonId}") }
            });
            await _ui.SendScreenAsync(chatId,
                "Введи новую дату и время урока в формате ДД.ММ.ГГГГ ЧЧ:ММ (например, 27.12.2026 16:15):",
                kb, ct);
            return;
        }

        // ---------- АДМИН: УЧЕНИКИ ----------
        if (data == "admin_students") { await _admin.ShowStudentsAsync(chatId, ct); return; }

        if (data == "student_add")
        {
            _store.AdminTemps[userId] = new AdminTemp { State = AdminState.AddStudentName };
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
            });
            await _ui.SendScreenAsync(chatId, "➕ Введи имя нового ученика (только буквы):", kb, ct);
            return;
        }

        if (data.StartsWith("add_grade_"))
        {
            if (!_store.AdminTemps.TryGetValue(userId, out var temp) || temp.State != AdminState.AddStudentGrade) return;
            temp.Grade = data.Replace("add_grade_", "");
            temp.Price = BotHelpers.GetPrice(temp.Grade);
            int.TryParse(temp.Grade, out var g);

            if (g <= 6)
            {
                temp.Subject = "Математика";
                temp.State = AdminState.AddStudentBio;
                var kb = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData("⏭ Пропустить", "add_skip_bio") },
                    new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
                });
                await _ui.SendScreenAsync(chatId, "Введи описание ученика (цели, особенности) или нажми «Пропустить»:", kb, ct);
            }
            else
            {
                temp.State = AdminState.AddStudentSubject;
                var kb = g == 9
                    ? new InlineKeyboardMarkup(new[]
                    {
                        new[] { InlineKeyboardButton.WithCallbackData("Алгебра", "add_subj_Алгебра"), InlineKeyboardButton.WithCallbackData("Геометрия", "add_subj_Геометрия") },
                        new[] { InlineKeyboardButton.WithCallbackData("Подготовка к ОГЭ", "add_subj_Подготовка к ОГЭ") },
                        new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
                    })
                    : new InlineKeyboardMarkup(new[]
                    {
                        new[] { InlineKeyboardButton.WithCallbackData("Алгебра", "add_subj_Алгебра"), InlineKeyboardButton.WithCallbackData("Геометрия", "add_subj_Геометрия") },
                        new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
                    });
                await _ui.SendScreenAsync(chatId, $"Класс {temp.Grade}, стандартная цена {temp.Price} ₽. Выбери предмет:", kb, ct);
            }
            return;
        }

        if (data.StartsWith("add_subj_"))
        {
            if (!_store.AdminTemps.TryGetValue(userId, out var temp) || temp.State != AdminState.AddStudentSubject) return;
            temp.Subject = data.Replace("add_subj_", "");
            temp.State = AdminState.AddStudentBio;
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⏭ Пропустить", "add_skip_bio") },
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
            });
            await _ui.SendScreenAsync(chatId, "Введи описание ученика (цели, особенности) или нажми «Пропустить»:", kb, ct);
            return;
        }

        if (data == "add_skip_bio")
        {
            if (!_store.AdminTemps.TryGetValue(userId, out var temp) || temp.State != AdminState.AddStudentBio) return;
            temp.Bio = "Не указано";
            temp.State = AdminState.AddStudentConfirmPrice;
            await ShowAddStudentConfirmPriceAsync(chatId, temp, ct);
            return;
        }

        if (data == "add_confirm_price")
        {
            if (_store.AdminTemps.TryGetValue(userId, out var temp))
                await _admin.SaveManualStudentAsync(chatId, userId, temp, ct);
            return;
        }

        if (data == "add_change_price")
        {
            if (_store.AdminTemps.TryGetValue(userId, out var temp))
            {
                temp.State = AdminState.AddCustomPrice;
                var kb = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
                });
                await _ui.SendScreenAsync(chatId, "Введи новую стоимость числом (например, 800):", kb, ct);
            }
            return;
        }

        if (data.StartsWith("student_view_")) { await _admin.ShowStudentCardAsync(chatId, int.Parse(data.Replace("student_view_", "")), ct); return; }
        if (data.StartsWith("student_edit_menu_")) { await _admin.ShowStudentEditMenuAsync(chatId, int.Parse(data.Replace("student_edit_menu_", "")), ct); return; }
        if (data.StartsWith("student_lessons_")) { await _admin.ShowStudentAdminLessonsAsync(chatId, int.Parse(data.Replace("student_lessons_", "")), ct); return; }

        if (data.StartsWith("student_edit_"))
        {
            var parts = data.Split('_');
            await _admin.HandleStudentEditFieldAsync(chatId, userId, int.Parse(parts[2]), parts[3], ct);
            return;
        }

        if (data.StartsWith("edit_sgrade_"))
        {
            var parts = data.Split('_');
            await _admin.UpdateStudentGradeAsync(chatId, int.Parse(parts[2]), parts[3], ct);
            return;
        }

        if (data.StartsWith("edit_ssubj_"))
        {
            var parts = data.Split('_');
            var id = int.Parse(parts[2]);
            var subj = string.Join("_", parts.Skip(3));
            await _admin.UpdateStudentSubjectAsync(chatId, id, subj, ct);
            return;
        }

        if (data.StartsWith("student_del_confirm_"))
        {
            var id = int.Parse(data.Replace("student_del_confirm_", ""));
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[]
                {
                    InlineKeyboardButton.WithCallbackData("🗑 Да, удалить навсегда", $"student_del_{id}"),
                    InlineKeyboardButton.WithCallbackData("⬅️ Отмена", $"student_view_{id}")
                }
            });
            await _ui.SendScreenAsync(chatId,
                "⚠️ Ученик будет удалён из БД вместе со всеми его уроками. Слоты освободятся. Точно удалить?",
                kb, ct);
            return;
        }

        if (data.StartsWith("student_del_"))
        {
            await _admin.DeleteStudentAsync(chatId, int.Parse(data.Replace("student_del_", "")), ct);
            return;
        }

        // ВАЖНО: сначала конкретные, потом общий student_book_
        if (data.StartsWith("student_book_slots_"))
        {
            var id = int.Parse(data.Replace("student_book_slots_", ""));
            await _calendar.ShowCalendarAsync(chatId, DateTime.Now.Year, DateTime.Now.Month, $"manual_{id}", ct);
            return;
        }

        if (data.StartsWith("student_book_manual_"))
        {
            var id = int.Parse(data.Replace("student_book_manual_", ""));
            _store.AdminTemps[userId] = new AdminTemp { State = AdminState.ManualBookTime, StudentId = id };
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученику", $"student_view_{id}") }
            });
            await _ui.SendScreenAsync(chatId,
                "Введи дату и время урока в формате ДД.ММ.ГГГГ ЧЧ:ММ (например, 27.12.2026 16:15):",
                kb, ct);
            return;
        }

        if (data.StartsWith("student_book_"))
        {
            var id = int.Parse(data.Replace("student_book_", ""));
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("📅 Выбрать из свободных слотов", $"student_book_slots_{id}") },
                new[] { InlineKeyboardButton.WithCallbackData("⌨️ Ввести дату/время вручную", $"student_book_manual_{id}") },
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К карточке", $"student_view_{id}") }
            });
            await _ui.SendScreenAsync(chatId, "➕ Как записать ученика на урок?", kb, ct);
            return;
        }

        // ВАЖНО: сначала student_bind_manual_, потом student_bind_
        if (data.StartsWith("student_bind_manual_"))
        {
            var id = int.Parse(data.Replace("student_bind_manual_", ""));
            _store.AdminTemps[userId] = new AdminTemp { State = AdminState.BindStudentTgId, StudentId = id };
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученику", $"student_view_{id}") }
            });
            await _ui.SendScreenAsync(chatId, "Введи числовой Telegram ID ученика (только цифры):", kb, ct);
            return;
        }

        if (data.StartsWith("student_bind_"))
        {
            var id = int.Parse(data.Replace("student_bind_", ""));
            await _admin.ShowBindTelegramAsync(chatId, id, ct);
            return;
        }
    }

    private async Task HandleMessageAsync(Message message, CancellationToken ct)
    {
        var chatId = message.Chat.Id;
        var userId = message.From!.Id;
        var text = message.Text;
        Console.WriteLine($"[{userId}] {(text ?? "<не текст>")}");

        await _ui.CleanChatAsync(chatId, message.MessageId, ct);

        if (!string.IsNullOrWhiteSpace(text) && text.StartsWith("/start bind_"))
        {
            var idStr = text.Replace("/start bind_", "").Trim();
            if (int.TryParse(idStr, out var studentId))
            {
                await _student.BindTelegramAsync(chatId, userId, studentId, ct);
                return;
            }
        }

        if (text == "/start" || text == "🏠 Меню" || text == "🏠 Админ-меню")
        {
            await _ui.SendMainMenuAsync(chatId, userId, ct);
            return;
        }

        if (text == "/student" && userId == _adminId)
        {
            _store.TrialSessions.Remove(userId);
            var kb = await _ui.GetStudentMenuAsync(userId);
            await _ui.SendScreenAsync(chatId, "👋 Меню ученика (тестовый режим):", kb, ct);
            return;
        }

        if (userId == _adminId)
        {
            var handledAdmin = await _admin.HandleAdminTextAsync(chatId, userId, text, ct);
            if (handledAdmin) return;
        }

        var handledStudent = await _student.HandleTrialTextAsync(chatId, userId, text, ct);
        if (handledStudent) return;

        await _ui.SendMainMenuAsync(chatId, userId, ct);
    }

    private async Task ShowAddStudentConfirmPriceAsync(long chatId, AdminTemp temp, CancellationToken ct)
    {
        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData($"✅ Подтвердить стоимость ({temp.Price} ₽)", "add_confirm_price") },
            new[] { InlineKeyboardButton.WithCallbackData("✏️ Изменить стоимость", "add_change_price") },
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
        });
        await _ui.SendScreenAsync(chatId,
            $"Ученик: {temp.Name}, {temp.Grade} класс, {temp.Subject}.\nСтоимость: {temp.Price} ₽. Подтверди или измени:",
            kb, ct);
    }
}