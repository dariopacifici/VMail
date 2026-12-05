using VMail.Models;

namespace VMail.Services;

/// <summary>
/// Keeps the attachments of scheduled messages on disk (<c>outbox/&lt;id&gt;/</c> next to
/// state.json, private to the user) until the message is sent or cancelled.
/// </summary>
public sealed class Outbox(string directory)
{
    public string Directory { get; } = directory;

    public List<ScheduledAttachment> Save(Guid id, IEnumerable<OutgoingAttachment> attachments)
    {
        var folder = Path.Combine(Directory, id.ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        AppPaths.MakePrivate(Directory, directory: true);
        AppPaths.MakePrivate(folder, directory: true);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ScheduledAttachment>();
        foreach (var attachment in attachments)
        {
            var name = MailService.UniqueName(used, MailService.SanitizeFileName(attachment.FileName));
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, attachment.Data);
            AppPaths.MakePrivate(path);
            result.Add(new ScheduledAttachment { FileName = attachment.FileName, ContentType = attachment.ContentType, Path = path });
        }

        return result;
    }

    public static IReadOnlyList<OutgoingAttachment> Load(ScheduledMessage message) =>
        message.Attachments
            .Select(a => File.Exists(a.Path)
                ? new OutgoingAttachment(a.FileName, a.ContentType, File.ReadAllBytes(a.Path))
                : throw new FileNotFoundException($"Allegato «{a.FileName}» non più disponibile.", a.Path))
            .ToList();

    public void Delete(Guid id)
    {
        try
        {
            var folder = Path.Combine(Directory, id.ToString("N"));
            if (System.IO.Directory.Exists(folder))
            {
                System.IO.Directory.Delete(folder, true);
            }
        }
        catch
        {
            // Leftovers are harmless.
        }
    }
}
