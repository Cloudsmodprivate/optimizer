using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Changes;
using CloudModz.Infrastructure.Registry;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

/// <summary>Constructor fluido: mantiene el catálogo legible y sin duplicación de metadatos.</summary>
internal sealed class TweakBuilder
{
    private readonly List<SystemChange> _changes = [];
    private readonly List<CompatibilityRequirement> _requirements = [];
    private readonly List<TweakProfile> _profiles = [];
    private readonly List<string> _tags = [];

    private TweakBuilder(string id, string name, TweakCategory category)
    {
        Id = id;
        Name = name;
        Category = category;
    }

    public string Id { get; }
    public string Name { get; }
    public TweakCategory Category { get; }
    public RiskLevel Risk { get; private set; } = RiskLevel.Safe;
    public string Benefit { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public bool NeedsRestart { get; private set; }

    public static TweakBuilder Create(string id, string name, TweakCategory category) => new(id, name, category);

    public TweakBuilder Why(string benefit)
    {
        Benefit = benefit;
        return this;
    }

    public TweakBuilder About(string description)
    {
        Description = description;
        return this;
    }

    public TweakBuilder WithRisk(RiskLevel risk)
    {
        Risk = risk;
        return this;
    }

    public TweakBuilder InProfiles(params TweakProfile[] profiles)
    {
        _profiles.AddRange(profiles);
        return this;
    }

    public TweakBuilder Tagged(params string[] tags)
    {
        _tags.AddRange(tags);
        return this;
    }

    public TweakBuilder RestartRequired()
    {
        NeedsRestart = true;
        return this;
    }

    public TweakBuilder Requires(params CompatibilityRequirement[] requirements)
    {
        _requirements.AddRange(requirements);
        return this;
    }

    public TweakBuilder Hkcu(string subKey, string? valueName, RegistryValueKind kind, object? data)
    {
        _changes.Add(new RegistryValueChange(RegistryHive.CurrentUser, subKey, valueName, kind, data));
        return this;
    }

    public TweakBuilder Hklm(string subKey, string? valueName, RegistryValueKind kind, object? data)
    {
        _changes.Add(new RegistryValueChange(RegistryHive.LocalMachine, subKey, valueName, kind, data));
        return this;
    }

    public TweakBuilder DwordCurrentUser(string subKey, string valueName, int data) =>
        Hkcu(subKey, valueName, RegistryValueKind.DWord, data);

    public TweakBuilder DwordMachine(string subKey, string valueName, int data) =>
        Hklm(subKey, valueName, RegistryValueKind.DWord, data);

    public TweakBuilder StringCurrentUser(string subKey, string valueName, string data) =>
        Hkcu(subKey, valueName, RegistryValueKind.String, data);

    public TweakBuilder StringMachine(string subKey, string valueName, string data) =>
        Hklm(subKey, valueName, RegistryValueKind.String, data);

    public TweakBuilder Service(string serviceName, int startType)
    {
        _changes.Add(new ServiceStartupChange(serviceName, startType));
        return this;
    }

    public TweakBuilder DisableService(string serviceName) => Service(serviceName, ServiceStartupChange.Disabled);

    public TweakBuilder ManualService(string serviceName) => Service(serviceName, ServiceStartupChange.Manual);

    public TweakBuilder Power(Guid subGroup, Guid setting, uint ac, uint? dc, string label)
    {
        _changes.Add(new PowerSettingChange(subGroup, setting, ac, dc, label));
        return this;
    }

    public TweakBuilder PowerPlan(Guid plan, string label)
    {
        _changes.Add(new PowerPlanChange(plan, label));
        return this;
    }

    public TweakBuilder ScheduledTask(string taskPath, bool enable)
    {
        _changes.Add(new ScheduledTaskChange(taskPath, enable));
        return this;
    }

    public TweakBuilder BootConfiguration(string setting, string value)
    {
        _changes.Add(new BcdSettingChange(setting, value));
        return this;
    }

    public TweakBuilder Custom(SystemChange change)
    {
        _changes.Add(change);
        return this;
    }

    public TweakDefinition Build()
    {
        if (_changes.Count == 0)
        {
            throw new InvalidOperationException($"El tweak '{Id}' no define ningún cambio.");
        }

        var requirements = _requirements.Count == 0
            ? new List<CompatibilityRequirement> { CompatibilityRequirement.Always }
            : _requirements;

        return new TweakDefinition
        {
            Id = Id,
            Name = Name,
            Description = Description,
            Category = Category,
            ExpectedBenefit = Benefit,
            Risk = Risk,
            Changes = _changes,
            Profiles = _profiles,
            Compatibility = requirements,
            Tags = _tags,
            RequiresRestart = NeedsRestart
        };
    }
}
