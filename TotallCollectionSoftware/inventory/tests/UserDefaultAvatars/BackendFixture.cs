using System.Reflection;
using Inventory.Shared.Dtos;
using Inventory.Shared.Entities;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

namespace Inventory.Api.Data
{
    // Only the real photo-owning entities are persisted. Other sets exist solely
    // to compile the full AuthController file; no role/inventory operation is tested.
    public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public DbSet<User> Users => Set<User>();
        public DbSet<SystemUser> SystemUsers => Set<SystemUser>();
        public DbSet<UserRole> UserRoles => Set<UserRole>();
        public DbSet<Role> Roles => Set<Role>();
        public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
        public DbSet<Permission> Permissions => Set<Permission>();
        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<User>().Ignore(x => x.ShiftGroup);
            b.Entity<SystemUser>().Ignore(x => x.Organization);
            b.Entity<UserRole>().HasKey(x => new { x.UserId, x.RoleId });
            b.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionId });
        }
    }
    public sealed class ShiftGroup { public int Id { get; set; } }
}

namespace Inventory.Api.Services
{
    // Unrelated methods used by MyPanelController (in the same production file).
    public interface IInventoryService
    {
        Task<List<ReferrerProductItem>> GetReferrerProductsAsync(int id, string? search, bool bypassFlag, Paging.Request? pagination);
        Task<List<ReferrerPayment>> GetReferrerPaymentsAsync(int id, Paging.Request? pagination);
    }
}

namespace Inventory.Api.Infrastructure
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class ModulePermissionAttribute(string module) : Attribute, IAsyncAuthorizationFilter
    {
        public Task OnAuthorizationAsync(AuthorizationFilterContext context) =>
            throw new InvalidOperationException("Unrelated permission filter invoked: " + module);
    }
}

namespace UserDefaultAvatarTests
{
    public sealed class TestEnvironment(string path) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "UserDefaultAvatars";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = path;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.Combine(path, "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
    public class NoCallsProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            throw new InvalidOperationException("Unexpected non-photo API: " + method?.Name);
    }
    public sealed record ImageResponse(int Status, string ContentType, string Base64);
}
