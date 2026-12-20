using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using TutorBot.Data;
using Microsoft.EntityFrameworkCore;
using TutorBot.Models;

namespace TutorBot.Services;

public class UiService
{
    private readonly ITelegramBotClient _bot;
    private readonly SessionStore _store;
    private readonly string _connectionString;
    private readonly long _adminId;
    private readonly HashSet<long> _bottomKeyboardSent = new();

    public string BotUsername { get; }

    public UiService(ITelegramBotClient bot, SessionStore store, string connectionString, long adminId, string botUsername)
    {
        _bot = bot;
        _store = store;
        _connectionString = connectionString;
        _adminId = adminId;
        BotUsername = botUsername;
    }

    public void TrackMessage(long chatId, int messageId)
    {
        _store.TrackMessage(chatId, messageId);
    }

    public async Task TryDeleteMessageAsync(long chatId, int messageId, CancellationToken ct)
    {
        try
        {
            await _bot.DeleteMessage(chatId, messageId, cancellationToken: ct);
        }
        catch { }
    }

    public async Task CleanChatAsync(long chatId, int? extraMessageId, CancellationToken ct)
    {
        var tracked = _store.PopTrackedMessages(chatId);
        foreach (var id in tracked)
            await TryDeleteMessageAsync(chatId, id, ct);

        if (extraMessageId.HasValue && !tracked.Contains(extraMessageId.Value))
            await TryDeleteMessageAsync(chatId, extraMessageId.Value, ct);
    }

    public async Task<Message> SendScreenAsync(long chatId, string text, ReplyMarkup? replyMarkup, CancellationToken ct)
    {
        var msg = await _bot.SendMessage(chatId, text, replyMarkup: replyMarkup, cancellationToken: ct);
        TrackMessage(chatId, msg.MessageId);
        return msg;
    }

    public async Task<Message> SendPushAsync(long chatId, string text, ReplyMarkup? replyMarkup, CancellationToken ct)
    {
        var msg = await _bot.SendMessage(chatId, text, replyMarkup: replyMarkup, cancellationToken: ct);
        TrackMessage(chatId, msg.MessageId);
        return msg;
    }

    public ReplyKeyboardMarkup GetBottomKeyboard(long userId)
    {
        var btnText = userId == _adminId ? "🏠 Админ-меню" : "🏠 Меню";
        return new ReplyKeyboardMarkup(new[]
        {
            new KeyboardButton[] { btnText }
        })
        {
            ResizeKeyboard = true,
            IsPersistent = true
        };
    }

    public InlineKeyboardMarkup GetAdminMenu()
    {
        return new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("📅 Расписание", "admin_schedule"), InlineKeyboardButton.WithCallbackData("👥 Ученики", "admin_students") },
            new[] { InlineKeyboardButton.WithCallbackData("🆕 Заявки / Пробные", "admin_apps") }
        });
    }

    public async Task<InlineKeyboardMarkup> GetStudentMenuAsync(long userId)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == userId);

        var rows = new List<InlineKeyboardButton[]>();

        if (st == null || !st.TrialUsed)
            rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🎁 Пробный урок (бесплатно)", "student_trial") });

        if (st != null && st.TrialConducted)
            rows.Add(new[] { InlineKeyboardButton.WithCallbackData("➕ Записаться на следующий урок", "student_next_lesson") });

        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("💰 Стоимость занятий", "student_prices") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("📅 Мои занятия", "student_lessons") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("❓ Помощь", "help") });

        return new InlineKeyboardMarkup(rows);
    }

    public async Task SendMainMenuAsync(long chatId, long userId, CancellationToken ct)
    {
        _store.TrialSessions.Remove(userId);
        _store.AdminTemps.Remove(userId);

        // Отправляем нижнюю кнопку ОДИН раз, без спама
        if (_bottomKeyboardSent.Add(userId))
        {
            var bottomKb = GetBottomKeyboard(userId);
            await _bot.SendMessage(chatId, "🏠", replyMarkup: bottomKb, cancellationToken: ct);
        }

        if (userId == _adminId)
        {
            await SendScreenAsync(chatId, "👋 Привет, Админ! Выбери раздел:", GetAdminMenu(), ct);
        }
        else
        {
            var studentKb = await GetStudentMenuAsync(userId);
            await SendScreenAsync(chatId, "👋 Привет! Я помогу записаться на занятия по математике (1–9 класс). Выбери действие:", studentKb, ct);
        }
    }
}