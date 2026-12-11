using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Power;

namespace CloudModz.Optimization.Catalog;

/// <summary>
/// Constructores compactos para la ampliación universal. Mantienen una única forma de
/// declarar cambios, de modo que ninguna entrada se convierta en una variante de otra.
/// </summary>
public static partial class TweakCatalog
{
    private static TweakDefinition RegDword(
        string id, string name, TweakCategory category, string about, string why,
        RiskLevel risk, TweakProfile[] profiles, string subKey, string value, int data,
        bool currentUser = false, bool restart = false, params CompatibilityRequirement[] requirements)
    {
        var builder = TweakBuilder.Create(id, name, category).About(about).Why(why).WithRisk(risk);
        if (profiles.Length > 0) builder.InProfiles(profiles);
        if (currentUser) builder.DwordCurrentUser(subKey, value, data);
        else builder.DwordMachine(subKey, value, data);
        if (restart) builder.RestartRequired();
        if (requirements.Length > 0) builder.Requires(requirements);
        return builder.Build();
    }

    private static TweakDefinition RegString(
        string id, string name, TweakCategory category, string about, string why,
        RiskLevel risk, TweakProfile[] profiles, string subKey, string value, string data,
        bool currentUser = false, bool restart = false, params CompatibilityRequirement[] requirements)
    {
        var builder = TweakBuilder.Create(id, name, category).About(about).Why(why).WithRisk(risk);
        if (profiles.Length > 0) builder.InProfiles(profiles);
        if (currentUser) builder.StringCurrentUser(subKey, value, data);
        else builder.StringMachine(subKey, value, data);
        if (restart) builder.RestartRequired();
        if (requirements.Length > 0) builder.Requires(requirements);
        return builder.Build();
    }

    private static TweakDefinition Svc(
        string id, string name, string about, string why, RiskLevel risk, TweakProfile[] profiles,
        string serviceName, bool disable = true, params CompatibilityRequirement[] requirements)
    {
        var builder = TweakBuilder.Create(id, name, TweakCategory.WindowsServices).About(about).Why(why).WithRisk(risk);
        if (profiles.Length > 0) builder.InProfiles(profiles);
        if (disable) builder.DisableService(serviceName); else builder.ManualService(serviceName);
        if (requirements.Length > 0) builder.Requires(requirements);
        return builder.Build();
    }

    private static TweakDefinition Pwr(
        string id, string name, TweakCategory category, string about, string why,
        RiskLevel risk, TweakProfile[] profiles, Guid subGroup, Guid setting, uint ac, uint? dc, string label,
        bool restart = false, params CompatibilityRequirement[] requirements)
    {
        var builder = TweakBuilder.Create(id, name, category).About(about).Why(why).WithRisk(risk)
            .Power(subGroup, setting, ac, dc, label);
        if (profiles.Length > 0) builder.InProfiles(profiles);
        if (restart) builder.RestartRequired();
        if (requirements.Length > 0) builder.Requires(requirements);
        return builder.Build();
    }

    private static TweakDefinition Task(
        string id, string name, TweakCategory category, string about, string why, RiskLevel risk, TweakProfile[] profiles,
        string taskPath, bool enable = false)
    {
        var builder = TweakBuilder.Create(id, name, category)
            .About(about).Why(why).WithRisk(risk).ScheduledTask(taskPath, enable);
        if (profiles.Length > 0) builder.InProfiles(profiles);
        return builder.Build();
    }
}
