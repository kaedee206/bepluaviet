using FoodOrder.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FoodOrder.Data;

public static class MenuSeeder
{
    private static readonly MenuItem[] DefaultItems =
    [
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111101"), Name = "Pho Bo Dac Biet", Description = "Pho bo tai nam gau nuoc dung ham xuong", Category = "Main", Price = 65000, PrepTimeSeconds = 5, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111102"), Name = "Bun Cha Ha Noi", Description = "Thit nuong than hoa an kem bun va rau song", Category = "Main", Price = 55000, PrepTimeSeconds = 6, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111103"), Name = "Com Tam Suon Bi Cha", Description = "Suon nuong mat ong, bi, cha trung", Category = "Main", Price = 60000, PrepTimeSeconds = 6, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111104"), Name = "Banh Mi Thit Nuong", Description = "Banh mi gion kep thit nuong, pate va do chua", Category = "Main", Price = 35000, PrepTimeSeconds = 3, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111105"), Name = "Goi Cuon Tom Thit", Description = "3 cuon tom thit cham tuong dau phong", Category = "Side", Price = 40000, PrepTimeSeconds = 3, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111106"), Name = "Tra Dao Cam Sa", Description = "Tra den u lanh voi dao mieng va sa", Category = "Drink", Price = 32000, PrepTimeSeconds = 2, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111107"), Name = "Ca Phe Sua Da", Description = "Ca phe phin truyen thong sua dac", Category = "Drink", Price = 28000, PrepTimeSeconds = 2, IsAvailable = true },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111108"), Name = "Nuoc Ep Cam Tuoi", Description = "Cam tuoi vat nguyen chat", Category = "Drink", Price = 35000, PrepTimeSeconds = 2, IsAvailable = true }
    ];

    public static async Task InitializeAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);

        if (await db.MenuItems.AnyAsync(ct))
            return;

        db.MenuItems.AddRange(DefaultItems);
        await db.SaveChangesAsync(ct);
    }
}
