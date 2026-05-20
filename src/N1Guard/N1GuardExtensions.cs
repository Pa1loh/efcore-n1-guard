using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace N1Guard;

public static class N1GuardExtensions
{
    /// <summary>
    /// Registra ContadorDeQueriesPorEscopo e InterceptorDePerformanceN1 como Scoped.
    /// Chame options.UseN1Guard(sp) dentro de AddDbContext para ativar.
    /// </summary>
    public static IServiceCollection AddN1Guard(this IServiceCollection services)
    {
        services.AddScoped<ContadorDeQueriesPorEscopo>();
        services.AddScoped<InterceptorDePerformanceN1>();
        return services;
    }

    /// <summary>
    /// Adiciona o InterceptorDePerformanceN1 ao DbContext.
    /// Use dentro de AddDbContext((sp, options) => options.UseN1Guard(sp)).
    /// </summary>
    public static DbContextOptionsBuilder UseN1Guard(
        this DbContextOptionsBuilder options,
        IServiceProvider serviceProvider) =>
        options.AddInterceptors(
            serviceProvider.GetRequiredService<InterceptorDePerformanceN1>());
}
