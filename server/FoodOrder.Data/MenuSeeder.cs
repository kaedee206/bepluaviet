using FoodOrder.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FoodOrder.Data;

public static class MenuSeeder
{
    private static readonly MenuItem[] DefaultItems =
    [
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111101"), Name = "Phở Bò Đặc Biệt", Description = "Phở bò tái nạm gầu, nước dùng hầm xương 12 giờ", Category = "Main", Price = 65000, PrepTimeSeconds = 5, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111102"), Name = "Bún Chả Hà Nội", Description = "Thịt nướng than hoa ăn kèm bún tươi và rau sống", Category = "Main", Price = 55000, PrepTimeSeconds = 6, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111103"), Name = "Cơm Tấm Sườn Bì Chả", Description = "Sườn nướng mật ong, bì thính, chả trứng hấp", Category = "Main", Price = 60000, PrepTimeSeconds = 6, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111104"), Name = "Bánh Mì Thịt Nướng", Description = "Bánh mì giòn kẹp thịt nướng, pate và đồ chua", Category = "Main", Price = 35000, PrepTimeSeconds = 3, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111105"), Name = "Gỏi Cuốn Tôm Thịt", Description = "3 cuốn tôm thịt tươi chấm tương đậu phộng", Category = "Side", Price = 40000, PrepTimeSeconds = 3, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111106"), Name = "Trà Đào Cam Sả", Description = "Trà đen ủ lạnh cùng đào miếng và sả thơm", Category = "Drink", Price = 32000, PrepTimeSeconds = 2, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111107"), Name = "Cà Phê Sữa Đá", Description = "Cà phê phin truyền thống pha sữa đặc", Category = "Drink", Price = 28000, PrepTimeSeconds = 2, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111108"), Name = "Nước Ép Cam Tươi", Description = "Cam tươi vắt nguyên chất không đường", Category = "Drink", Price = 35000, PrepTimeSeconds = 2, IsAvailable = true }
    ];

    public static async Task InitializeAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);

        var existing = await db.MenuItems.ToDictionaryAsync(m => m.Id, ct);
        var changed = false;

        foreach (var item in DefaultItems)
        {
            if (!existing.TryGetValue(item.Id, out var current))
            {
                db.MenuItems.Add(item);
                changed = true;
            }
            else if (current.Name != item.Name || current.Description != item.Description)
            {
                current.Name = item.Name;
                current.Description = item.Description;
                changed = true;
            }
        }

        if (changed)
            await db.SaveChangesAsync(ct);
    }
}
