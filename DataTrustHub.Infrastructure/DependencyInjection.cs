using DataTrustHub.Domain.Abstractions;
using DataTrustHub.Domain.Auditing;
using DataTrustHub.Domain.Clearances;
using DataTrustHub.Domain.DataItems;
using DataTrustHub.Domain.Memberships;
using DataTrustHub.Domain.Organizations;
using DataTrustHub.Domain.Policies;
using DataTrustHub.Domain.ReadModels.Auditing;
using DataTrustHub.Domain.ReadModels.ClassificationOptions;
using DataTrustHub.Domain.ReadModels.Clearances;
using DataTrustHub.Domain.ReadModels.DataItems;
using DataTrustHub.Domain.ReadModels.Memberships;
using DataTrustHub.Domain.ReadModels.Organizations;
using DataTrustHub.Domain.ReadModels.Policies;
using DataTrustHub.Domain.ReadModels.Registrations;
using DataTrustHub.Domain.ReadModels.Shares;
using DataTrustHub.Domain.ReadModels.Users;
using DataTrustHub.Domain.Registrations;
using DataTrustHub.Domain.Shares;
using DataTrustHub.Domain.Users;
using DataTrustHub.Infrastructure.Notifications;
using DataTrustHub.Infrastructure.Persistance;
using DataTrustHub.Infrastructure.Persistance.Auditing;
using DataTrustHub.Infrastructure.Persistance.ReadModels;
using DataTrustHub.Infrastructure.Persistance.Repositories;
using DataTrustHub.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DataTrustHub.Infrastructure
{
    public static class InfrastructureDependencyInjection
    {
        /// <summary>Registers the database context and infrastructure services.</summary>
        /// <param name="services">Service collection.</param>
        /// <returns>An <see cref="IServiceCollection"/>.</returns>
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            // The audit log builds its own context from these same options, so it retries too (ADR-0016)
            services.AddDbContext<DContext>(options =>
            {
                options.UseSqlServer(
                    configuration.GetConnectionString("DefaultConnection"),
                    sqlServer => sqlServer.EnableRetryOnFailure(
                        SqlServerRetryPolicy.MaxRetryCount,
                        SqlServerRetryPolicy.MaxRetryDelay,
                        errorNumbersToAdd: null));
            });

            // The hasher reads its iteration count from PasswordHasherOptions; Identity's default unless a host configures it
            services.AddOptions<PasswordHasherOptions>();
            services.AddSingleton<IPasswordHasher, PasswordHasher>();
            AddRepositories(services);
            AddReadSide(services);
            AddAuditLog(services);
            AddRegistrationNotifier(services, configuration);

            return services;
        }

        // Emails the applicant after approve or reject (ADR-0027). Without Email:Endpoint or Email:SenderAddress the
        // notifier sends nothing and the startup log says so; a set Endpoint that is not an https address stops the
        // host at startup. A singleton: the email client is thread-safe and reused
        private static void AddRegistrationNotifier(IServiceCollection services, IConfiguration configuration)
        {
            services.AddOptions<EmailOptions>()
                .Bind(configuration.GetSection(EmailOptions.SectionName))
                .Validate(options => options.HasValidEndpoint(), EmailOptions.InvalidEndpointMessage)
                .ValidateOnStart();
            services.AddSingleton<IRegistrationNotifier>(provider =>
                provider.GetRequiredService<IOptions<EmailOptions>>().Value.IsEnabled
                    ? ActivatorUtilities.CreateInstance<AcsRegistrationNotifier>(provider)
                    : new DisabledRegistrationNotifier());
            services.AddHostedService<EmailNotificationsStartupLog>();
        }

        // Scoped like DContext, so the repositories of one request share it with the unit of work (ADR-0012)
        private static void AddRepositories(IServiceCollection services)
        {
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IOrganizationRepository, OrganizationRepository>();
            services.AddScoped<IPolicyRepository, PolicyRepository>();
            services.AddScoped<IClearanceRepository, ClearanceRepository>();
            services.AddScoped<IDataItemRepository, DataItemRepository>();
            services.AddScoped<IMembershipRepository, MembershipRepository>();
            services.AddScoped<IRegistrationRequestRepository, RegistrationRequestRepository>();
            services.AddScoped<IShareRepository, ShareRepository>();
            services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<DContext>());
        }

        // The read-side ports of the query handlers (ADR-0012 step 4), scoped like the DContext they read. The data
        // item and share read sides need the clock for the read rule's now (D3'') and for active shares (S5); the
        // system clock unless one is registered
        private static void AddReadSide(IServiceCollection services)
        {
            services.TryAddSingleton(TimeProvider.System);
            services.AddScoped<IDataItemQueries, DataItemQueries>();
            services.AddScoped<IClassificationOptionQueries, ClassificationOptionQueries>();
            services.AddScoped<IOrganizationQueries, OrganizationQueries>();
            services.AddScoped<IMembershipQueries, MembershipQueries>();
            services.AddScoped<IPolicyQueries, PolicyQueries>();
            services.AddScoped<IClearanceQueries, ClearanceQueries>();
            services.AddScoped<IUserQueries, UserQueries>();
            services.AddScoped<IRegistrationRequestQueries, RegistrationRequestQueries>();
            services.AddScoped<IAuditRecordQueries, AuditRecordQueries>();
            services.AddScoped<IShareQueries, ShareQueries>();
        }

        // Scoped like the context options it builds its own short-lived context from; it never shares the
        // request's DContext, so an audit record is saved apart from the command's unit of work (ADR-0016)
        private static void AddAuditLog(IServiceCollection services) =>
            services.AddScoped<IAuditLog, AuditLog>();
    }
}
