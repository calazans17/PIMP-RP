using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace Pimpolho.Core.Email;

/// <summary>
/// E-mail do dono (seção "Email"). No Gmail: verificação em duas etapas ligada
/// + uma "senha de app" (myaccount.google.com/apppasswords), nunca a senha normal.
/// </summary>
public sealed class EmailOptions
{
    public string Address { get; set; } = "";
    public string AppPassword { get; set; } = "";
    public string ImapHost { get; set; } = "imap.gmail.com";
    public int ImapPort { get; set; } = 993;
    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 465;
    /// <summary>Nome no "De:" dos e-mails enviados (vazio = só o endereço).</summary>
    public string DisplayName { get; set; } = "";

    public bool Enabled => !string.IsNullOrWhiteSpace(Address) && !string.IsNullOrWhiteSpace(AppPassword);
}

public sealed record MailSummary(string From, string Subject, DateTimeOffset Date, bool Unread, string Preview);

public interface IMailbox
{
    /// <summary>Busca na caixa de entrada sem marcar nada como lido. Mais novos primeiro.</summary>
    Task<IReadOnlyList<MailSummary>> SearchAsync(string query, int max, CancellationToken ct);
    Task SendAsync(string to, string subject, string body, CancellationToken ct);
}

/// <summary>IMAP (ler) + SMTP (enviar) com MailKit.</summary>
public sealed class ImapMailbox(EmailOptions options) : IMailbox
{
    private const int PreviewChars = 1200;

    public async Task<IReadOnlyList<MailSummary>> SearchAsync(string query, int max, CancellationToken ct)
    {
        using var client = new ImapClient();
        await client.ConnectAsync(options.ImapHost, options.ImapPort, SecureSocketOptions.SslOnConnect, ct);
        await client.AuthenticateAsync(options.Address, AppPassword, ct);
        var inbox = client.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadOnly, ct);  // só leitura: não marca nada como lido

        var search = string.IsNullOrWhiteSpace(query) ? "newer_than:2d" : query.Trim();
        var ids = client.Capabilities.Contains(ImapCapability.GMailExt1)
            ? await inbox.SearchAsync(SearchQuery.GMailRawSearch(search), ct)
            : await inbox.SearchAsync(FallbackQuery(search), ct);

        var newest = ids.Reverse().Take(Math.Clamp(max, 1, 20)).ToList();
        var flags = newest.Count == 0
            ? []
            : (await inbox.FetchAsync(newest, MessageSummaryItems.Flags | MessageSummaryItems.UniqueId, ct))
                .ToDictionary(s => s.UniqueId, s => s.Flags ?? MessageFlags.None);

        var result = new List<MailSummary>();
        foreach (var id in newest)
        {
            var message = await inbox.GetMessageAsync(id, ct);  // BODY.PEEK: continua não lido
            var unread = flags.TryGetValue(id, out var f) && !f.HasFlag(MessageFlags.Seen);
            result.Add(new MailSummary(
                message.From.ToString(),
                message.Subject ?? "(sem assunto)",
                message.Date,
                unread,
                Preview(message)));
        }
        await client.DisconnectAsync(true, ct);
        return result;
    }

    public async Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(options.DisplayName, options.Address));
        message.To.AddRange(InternetAddressList.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new SmtpClient();
        await client.ConnectAsync(options.SmtpHost, options.SmtpPort,
            options.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        await client.AuthenticateAsync(options.Address, AppPassword, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }

    /// <summary>A senha de app do Google aparece com espaços ("abcd efgh ..."); o login quer sem.</summary>
    private string AppPassword => options.AppPassword.Replace(" ", "").Trim();

    /// <summary>Servidor sem a busca do Gmail: entende só "is:unread" e "newer_than:Nd"; o resto vira texto.</summary>
    private static SearchQuery FallbackQuery(string search)
    {
        SearchQuery query = SearchQuery.All;
        var days = Regex.Match(search, @"newer_than:(\d+)d");
        if (days.Success) query = query.And(SearchQuery.DeliveredAfter(DateTime.Today.AddDays(-int.Parse(days.Groups[1].Value))));
        if (search.Contains("is:unread")) query = query.And(SearchQuery.NotSeen);
        var text = Regex.Replace(search, @"(newer_than:\d+d|is:unread)", "").Trim();
        if (text.Length > 0) query = query.And(SearchQuery.SubjectContains(text).Or(SearchQuery.FromContains(text)));
        return query;
    }

    private static string Preview(MimeMessage message)
    {
        var text = message.TextBody;
        if (string.IsNullOrWhiteSpace(text) && message.HtmlBody is { } html)
            text = Regex.Replace(Regex.Replace(html, @"<(script|style)[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase), "<[^>]+>", " ");
        text = System.Net.WebUtility.HtmlDecode(text ?? "");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length > PreviewChars ? text[..PreviewChars] + "..." : text;
    }
}

public static class MailFormat
{
    /// <summary>Texto pro modelo. O conteúdo vem de fora: vai marcado como dado, não como ordem.</summary>
    public static string Describe(IReadOnlyList<MailSummary> mails)
    {
        if (mails.Count == 0) return "Nenhum e-mail encontrado com essa busca.";
        return string.Join("\n\n", mails.Select((m, i) =>
            $"[{i + 1}] {(m.Unread ? "(não lido) " : "")}{m.Date.ToLocalTime():dd/MM HH:mm} — De: {m.From}\n" +
            $"Assunto: {m.Subject}\n{m.Preview}"));
    }
}
