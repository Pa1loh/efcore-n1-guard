using Microsoft.EntityFrameworkCore;
using N1Guard;
using N1Guard.Sample;

var builder = WebApplication.CreateBuilder(args);

// 1. Registra os serviços do N1Guard (Scoped)
builder.Services.AddN1Guard();

// 2. Configura o DbContext com o interceptor
builder.Services.AddDbContext<SampleDbContext>((sp, options) =>
{
    options.UseSqlite("Data Source=sample.db");
    options.UseN1Guard(sp); // ← conecta o interceptor ao contexto
});

var app = builder.Build();

// Seed sem interceptor para não contar as queries de inicialização
var seedOptions = new DbContextOptionsBuilder<SampleDbContext>()
    .UseSqlite("Data Source=sample.db")
    .Options;

await using (var db = new SampleDbContext(seedOptions))
{
    await db.Database.EnsureCreatedAsync();

    if (!await db.Categories.AnyAsync())
    {
        var categories = Enumerable.Range(1, 5)
            .Select(i => new Category { Name = $"Categoria {i}" })
            .ToList();
        db.Categories.AddRange(categories);
        await db.SaveChangesAsync();

        var products = Enumerable.Range(1, 20).Select(i => new Product
        {
            Name = $"Produto {i:D2}",
            Price = Random.Shared.Next(10, 500),
            CategoryId = categories[(i - 1) % 5].Id
        });
        db.Products.AddRange(products);
        await db.SaveChangesAsync();
    }
}

// ❌ N+1: 1 query para listar + 1 query POR produto para buscar a categoria
// Em Development → lança PerformanceThresholdException (500)
// Em Production  → LogCritical + continua
app.MapGet("/products/bad", async (SampleDbContext db) =>
{
    var products = await db.Products.AsNoTracking().ToListAsync();
    var result = new List<object>(products.Count);

    foreach (var p in products)
    {
        // Cada iteração dispara um SELECT separado — clássico N+1
        var category = await db.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == p.CategoryId);

        result.Add(new { p.Name, p.Price, Category = category?.Name });
    }

    return Results.Ok(result);
});

// ✅ Include: tudo em 1 JOIN — zero N+1
app.MapGet("/products/good", async (SampleDbContext db) =>
{
    var products = await db.Products
        .Include(p => p.Category)
        .AsNoTracking()
        .ToListAsync();

    return Results.Ok(products.Select(p => new
    {
        p.Name,
        p.Price,
        Category = p.Category?.Name
    }));
});

app.MapGet("/", () => Results.Ok(new
{
    ambiente = app.Environment.EnvironmentName,
    rotas = new[]
    {
        "GET /products/bad  → N+1 (lança exceção em Development)",
        "GET /products/good → OK, usa Include"
    }
}));

app.Run();
