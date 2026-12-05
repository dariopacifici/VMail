using MailKit;
using VMail.Models;

namespace VMail.Services;

public interface IMailService
{
    Task VerifyAsync(AccountSettings account, string password, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MailFolderInfo>> GetFoldersAsync(
        AccountSettings account,
        string password,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MailMessageSummary>> GetMessagesAsync(
        AccountSettings account,
        string password,
        string folderName,
        int limit,
        CancellationToken cancellationToken = default);
    Task<MailMessageContent> GetMessageAsync(
        AccountSettings account,
        string password,
        string folderName,
        UniqueId id,
        CancellationToken cancellationToken = default);
    Task SendAsync(
        AccountSettings account,
        string password,
        OutgoingMessage message,
        CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}
