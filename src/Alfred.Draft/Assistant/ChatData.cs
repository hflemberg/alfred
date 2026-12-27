using Microsoft.EntityFrameworkCore;

// The chats with Alfred. Texts are the owner's own and are never logged.
public class ChatThread
{
    public long ChatId { get; set; }
    public string Title { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    // When the chat was last used. The overview lists the last used first.
    public DateTime UpdatedUtc { get; set; }
    // What the older messages were about, so they are not sent to the model again.
    public string? Summary { get; set; }
    public long? SummarisedThroughId { get; set; }

    public static void Configure(ModelBuilder model)
    {
        model.Entity<ChatThread>(e =>
        {
            e.ToTable("ChatThread");
            e.HasKey(x => x.ChatId);
            e.Property(x => x.Title).HasMaxLength(100);
            e.Property(x => x.Summary).HasColumnType("nvarchar(max)");
        });
        model.Entity<ChatMessage>(e =>
        {
            e.ToTable("ChatMessage");
            e.HasKey(x => x.MessageId);
            e.Property(x => x.Role).HasMaxLength(10);
            e.Property(x => x.Text).HasColumnType("nvarchar(max)");
            e.HasIndex(x => new { x.ChatId, x.MessageId });
            e.HasOne<ChatThread>().WithMany().HasForeignKey(x => x.ChatId);
        });
    }
}

public class ChatMessage
{
    public const string User = "user", Alfred = "assistant";
    public long MessageId { get; set; }
    public long ChatId { get; set; }
    public string Role { get; set; } = User;
    public string Text { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}
