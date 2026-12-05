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
    Task DeleteMessagesAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, CancellationToken cancellationToken = default);
    Task MoveMessagesAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, string destinationFolder, CancellationToken cancellationToken = default);
    Task ArchiveMessagesAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, CancellationToken cancellationToken = default);
    Task SetSeenAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, bool seen, CancellationToken cancellationToken = default);

    Task CreateFolderAsync(AccountSettings account, string password, string? parentFullName,
        string name, CancellationToken cancellationToken = default);
    Task RenameFolderAsync(AccountSettings account, string password, string fullName,
        string? newParentFullName, string newName, CancellationToken cancellationToken = default);
    Task DeleteFolderAsync(AccountSettings account, string password, string fullName,
        CancellationToken cancellationToken = default);

    /// <summary>Moves messages into the Gmail label used for snoozed mail (created if needed).</summary>
    Task SnoozeAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, CancellationToken cancellationToken = default);
    /// <summary>Moves snoozed messages (by Message-ID) back to the inbox as unread. Returns the ids found.</summary>
    Task<IReadOnlyList<string>> UnsnoozeAsync(AccountSettings account, string password,
        IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken = default);

    Task DisconnectAsync();
}
