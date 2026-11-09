using Microsoft.EntityFrameworkCore;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Domain.Users;

namespace StudentEscrow.Infrastructure.Jobs;

public static class JobModel
{
    public static void Configure(ModelBuilder model)
    {
        var post = model.Entity<JobPost>();
        post.HasKey(x => x.Id);
        post.Property(x => x.Title).HasMaxLength(120);
        post.Property(x => x.Description).HasMaxLength(3800);
        post.Property(x => x.AcceptanceCriteria).HasMaxLength(4000);
        post.Property(x => x.ProductType).HasMaxLength(16);
        post.Property(x => x.Category).HasMaxLength(32);
        post.Property(x => x.DurationUnit).HasMaxLength(16);
        post.Property(x => x.Status).HasMaxLength(16);
        // The marketplace lists open requests newest first; expiry scans open requests by deadline.
        post.HasIndex(x => new { x.Status, x.CreatedAt });
        post.HasIndex(x => new { x.Status, x.ExpiresAt });
        post.HasIndex(x => x.BuyerUserId);
        post.HasOne<User>().WithMany().HasForeignKey(x => x.BuyerUserId).OnDelete(DeleteBehavior.Restrict);
        post.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);

        var offer = model.Entity<JobOffer>();
        offer.HasKey(x => x.Id);
        offer.Property(x => x.Message).HasMaxLength(2000);
        offer.Property(x => x.Status).HasMaxLength(16);
        offer.HasIndex(x => new { x.JobPostId, x.SellerUserId }).IsUnique();
        offer.HasIndex(x => new { x.SellerUserId, x.UpdatedAt });
        offer.HasOne<JobPost>().WithMany().HasForeignKey(x => x.JobPostId).OnDelete(DeleteBehavior.Restrict);
        offer.HasOne<User>().WithMany().HasForeignKey(x => x.SellerUserId).OnDelete(DeleteBehavior.Restrict);
        offer.HasOne<OrderDraft>().WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
    }
}
