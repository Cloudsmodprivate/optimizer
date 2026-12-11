using CloudModz.App.Mvvm;

namespace CloudModz.App.ViewModels;

/// <summary>Vista dedicada a las recomendaciones reales del análisis, sin duplicar su lógica.</summary>
public sealed class SmartRecommendationsViewModel : ObservableObject
{
    public SmartRecommendationsViewModel(ProfilesViewModel profiles) => Profiles = profiles;

    public ProfilesViewModel Profiles { get; }

    public Task LoadAsync(CancellationToken ct) => Profiles.LoadAsync(ct);
}