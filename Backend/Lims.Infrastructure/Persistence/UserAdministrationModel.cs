using Lims.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lims.Infrastructure.Persistence;

internal static class UserAdministrationModel
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<UserAdministrationAudit>(b =>
        {
            b.ToTable("user_administration_audit"); b.HasKey(p => p.Id);
            b.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(p => p.UserId).HasColumnName("user_id");
            b.Property(p => p.ActorUserId).HasColumnName("actor_user_id");
            b.Property(p => p.Action).HasColumnName("action").HasMaxLength(40);
            b.Property(p => p.At).HasColumnName("changed_at");
            b.Property(p => p.Before).HasColumnName("before_state");
            b.Property(p => p.After).HasColumnName("after_state");
            b.Property(p => p.PasswordChanged).HasColumnName("password_changed");
            b.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<User>().WithMany().HasForeignKey(p => p.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(p => new { p.UserId, p.At });
        });
    }
}
