using Microsoft.EntityFrameworkCore;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Domain.Users;

namespace StudentEscrow.Infrastructure.Orders;

public static class EscrowModel
{
    public static void Configure(ModelBuilder model)
    {
        var draft = model.Entity<OrderDraft>();
        draft.HasKey(x => x.Id);
        draft.HasIndex(x => new { x.DeploymentId, x.ClientReference }).IsUnique();
        draft.HasIndex(x => x.BuyerUserId);
        draft.HasOne<User>().WithMany().HasForeignKey(x => x.BuyerUserId).OnDelete(DeleteBehavior.Restrict);
        draft.HasOne<ChainDeployment>().WithMany().HasForeignKey(x => x.DeploymentId).OnDelete(DeleteBehavior.Restrict);
        draft.Property(x => x.Description).HasMaxLength(4000);
        draft.Property(x => x.AcceptanceCriteria).HasMaxLength(4000);
        draft.Property(x => x.StandardTermsVersion).HasMaxLength(32);
        draft.Property(x => x.ProductType).HasMaxLength(16);
        draft.Property(x => x.Category).HasMaxLength(32);
        draft.HasIndex(x => x.ParentDraftId);
        draft.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.ParentDraftId).OnDelete(DeleteBehavior.Restrict);
        var addendum = model.Entity<OrderAddendum>();
        addendum.HasKey(x => x.Id);
        addendum.HasIndex(x => new { x.RootDraftId, x.CreatedAt });
        addendum.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.RootDraftId).OnDelete(DeleteBehavior.Restrict);
        addendum.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        addendum.HasOne<User>().WithMany().HasForeignKey(x => x.ProposerUserId).OnDelete(DeleteBehavior.Restrict);
        addendum.Property(x => x.ProposerRole).HasMaxLength(16);
        addendum.Property(x => x.AmountWei).HasMaxLength(38);
        addendum.Property(x => x.Description).HasMaxLength(4000);
        addendum.Property(x => x.AcceptanceCriteria).HasMaxLength(4000);
        addendum.Property(x => x.Status).HasMaxLength(16);
        draft.Property(x => x.Kind).HasMaxLength(16);
        draft.Property(x => x.License).HasMaxLength(16);
        draft.Property(x => x.Deliverables).HasMaxLength(2000);
        var amendment = model.Entity<ContractAmendment>();
        amendment.HasKey(x => x.Id);
        amendment.HasIndex(x => new { x.RoomDraftId, x.CreatedAt });
        amendment.HasIndex(x => new { x.DraftId, x.Number }).IsUnique().HasFilter("[Number] IS NOT NULL");
        amendment.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        amendment.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.RoomDraftId).OnDelete(DeleteBehavior.Restrict);
        amendment.HasOne<User>().WithMany().HasForeignKey(x => x.ProposerUserId).OnDelete(DeleteBehavior.Restrict);
        amendment.Property(x => x.ProposerRole).HasMaxLength(16);
        amendment.Property(x => x.Title).HasMaxLength(200);
        amendment.Property(x => x.Content).HasMaxLength(4000);
        amendment.Property(x => x.Status).HasMaxLength(16);
        amendment.Property(x => x.PreviousHash).HasMaxLength(66);
        amendment.Property(x => x.Hash).HasMaxLength(66);
        var preview = model.Entity<PreviewRound>();
        preview.HasKey(x => x.Id);
        preview.HasIndex(x => new { x.RoomDraftId, x.CreatedAt });
        preview.HasIndex(x => new { x.DraftId, x.Round }).IsUnique();
        preview.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        preview.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.RoomDraftId).OnDelete(DeleteBehavior.Restrict);
        preview.HasOne<OrderFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        preview.Property(x => x.Note).HasMaxLength(2000);
        preview.Property(x => x.BuyerNote).HasMaxLength(2000);
        preview.Property(x => x.Status).HasMaxLength(16);
        var risk = model.Entity<RiskAssessment>();
        risk.HasKey(x => x.Id);
        risk.HasIndex(x => new { x.DraftId, x.EvaluatedAt });
        risk.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        risk.Property(x => x.Level).HasMaxLength(16);
        risk.Property(x => x.ScoringSource).HasMaxLength(16);
        risk.Property(x => x.ModelVersion).HasMaxLength(32);
        risk.Property(x => x.FeatureVersion).HasMaxLength(16);
        risk.Property(x => x.DataSource).HasMaxLength(32);
        risk.Property(x => x.FeaturesJson).HasMaxLength(1000);
        var file = model.Entity<OrderFile>();
        file.HasKey(x => x.Id);
        file.HasIndex(x => new { x.DraftId, x.Kind }).IsUnique().HasFilter("[Kind] = 'product'");
        file.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        file.Property(x => x.FileName).HasMaxLength(150);
        file.Property(x => x.Kind).HasMaxLength(16);
        file.Property(x => x.Sha256).HasMaxLength(66);
        file.Property(x => x.Content).HasColumnType("varbinary(max)");
        var chat = model.Entity<ChatMessage>();
        chat.HasKey(x => new { x.DraftId, x.Seq });
        chat.Property(x => x.Seq).ValueGeneratedNever();
        chat.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        chat.HasOne<User>().WithMany().HasForeignKey(x => x.SenderUserId).OnDelete(DeleteBehavior.Restrict);
        chat.HasOne<OrderFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        chat.Property(x => x.SenderRole).HasMaxLength(16);
        chat.Property(x => x.Text).HasMaxLength(2000);
        chat.Property(x => x.Kind).HasMaxLength(24);
        chat.Property(x => x.RequestedFrom).HasMaxLength(16);
        var dispute = model.Entity<DisputeCase>();
        dispute.HasKey(x => x.Id);
        dispute.HasIndex(x => x.DraftId).IsUnique();
        dispute.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        dispute.HasOne<User>().WithMany().HasForeignKey(x => x.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
        dispute.HasOne<User>().WithMany().HasForeignKey(x => x.RuledByUserId).OnDelete(DeleteBehavior.Restrict);
        dispute.Property(x => x.OpenedByRole).HasMaxLength(16);
        dispute.Property(x => x.Reason).HasMaxLength(32);
        dispute.Property(x => x.Detail).HasMaxLength(2000);
        dispute.Property(x => x.RulingText).HasMaxLength(2000);
        var download = model.Entity<FileDownloadLog>();
        download.HasKey(x => x.Id);
        download.HasIndex(x => new { x.DraftId, x.DownloadedAt });
        download.HasOne<OrderFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        download.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        download.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        download.Property(x => x.Role).HasMaxLength(16);
        var chatRead = model.Entity<ChatReadState>();
        chatRead.HasKey(x => new { x.DraftId, x.UserId });
        chatRead.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
        chatRead.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        var dep = model.Entity<ChainDeployment>();
        dep.HasKey(x => x.Id);
        dep.Property(x => x.Status).HasMaxLength(32);
        model.Entity<ChainBlock>().HasKey(x => new { x.DeploymentId, x.Number });
        var ev = model.Entity<ChainEvent>();
        ev.HasKey(x => new { x.DeploymentId, x.TransactionHash, x.LogIndex });
        ev.HasIndex(x => new { x.DeploymentId, x.BlockNumber });
        ev.HasIndex(x => new { x.DeploymentId, x.OrderId });
        ev.Property(x => x.Name).HasMaxLength(40);
        var arbiter = model.Entity<ChainArbiter>();
        arbiter.HasKey(x => new { x.DeploymentId, x.Address });
        arbiter.Property(x => x.Address).HasMaxLength(42);
        var order = model.Entity<ChainOrder>();
        order.HasKey(x => new { x.DeploymentId, x.OrderId });
        order.HasIndex(x => new { x.DeploymentId, x.Buyer, x.ClientReference }).IsUnique();
        order.Property(x => x.State).HasMaxLength(16);
        foreach (var type in new[] { typeof(OrderDraft), typeof(ChainDeployment), typeof(ChainEvent), typeof(ChainOrder), typeof(ChainBlock) })
        {
            foreach (var property in model.Entity(type).Metadata.GetProperties().Where(p => p.ClrType == typeof(string)))
            {
                if (property.Name is "Buyer" or "Seller" or "Arbiter" or "ContractAddress") property.SetMaxLength(42);
                else if (property.Name.Contains("Hash") || property.Name == "ClientReference") property.SetMaxLength(66);
                else if (property.Name.EndsWith("Wei")) property.SetMaxLength(38);
                else if (property.Name == "OrderId") property.SetMaxLength(78);
            }
        }
    }
}
