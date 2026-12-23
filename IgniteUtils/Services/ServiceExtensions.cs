using Google.Protobuf.WellKnownTypes;
using InstanceUtils.Services.Commands.Contexts;
using InstanceUtils.Services.WebPanel;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.Text;
using IgniteAPI.Models.Commands;

namespace InstanceUtils.Services
{
    public static class ServiceExtensions
    {
        public static IServiceCollection AddCoreServices(this IServiceCollection services)
        {
            //Register Singletons with base service type
            services.AddSingletonWithBase<PatchService>();
            services.AddSingletonWithBase<ServerStateService>();
            services.AddSingletonWithBase<AssemblyResolverService>();
            services.AddSingletonWithBase<CommandService>();


            services.AddSingleton<ManagerLink>();
            services.AddScoped<CommandContextAccessor>();
            services.AddScoped<ICommandContext>(sp => sp.GetRequiredService<CommandContextAccessor>().context);

            return services;
        }


        /// <summary>
        /// Creates an instance of the specified type, optionally using dependency injection services if provided.
        /// </summary>
        /// <remarks>If a service provider is supplied, constructor dependencies are resolved using
        /// dependency injection. If instantiation via dependency injection fails, the method attempts to create the
        /// instance using reflection. If both approaches fail, an exception is thrown. This method supports
        /// instantiating types with non-public constructors when dependency injection is not used.</remarks>
        /// <param name="type">The type of object to create. Must be a concrete, instantiable type.</param>
        /// <param name="services">An optional service provider used to resolve constructor dependencies. If null, the instance is created
        /// using reflection without dependency injection.</param>
        /// <returns>An instance of the specified type, or null if instantiation fails and no services are provided.</returns>
        /// <exception cref="InvalidOperationException">Thrown if both dependency injection and reflection-based instantiation fail for the specified type.</exception>
        public static object CreateInstance(System.Type type, IServiceProvider? services)
        {
            try
            {
                //No DI container? Fallback to plain reflection
                if (services == null)
                    return Activator.CreateInstance(type, nonPublic: true)!;


                //just use the main provider. Maybe add scoped stuff in future
                return ActivatorUtilities.CreateInstance(services, type);
            }
            catch (Exception ex)
            {
                // ?? Fallback to reflection if DI creation fails
                AnsiConsole.MarkupLineInterpolated(
                $"[bold red][[DI]][/] Failed to create instance of [yellow]{type.Name}[/]: {ex.Message}");

                if (services == null)
                    return null;

                try
                {
                    return Activator.CreateInstance(type, nonPublic: true)!;
                }
                catch (Exception innerEx)
                {
                    throw new InvalidOperationException(
                        $"Unable to create instance of type {type.FullName}. " +
                        $"DI failed and fallback instantiation also failed.",
                        innerEx);
                }
            }
        }

    }
}
