using IPSwitcher.App.Localization;
using IPSwitcher.Core.Models;

namespace IPSwitcher.App.ViewModels;

public sealed class ProfileItem(NetworkProfile profile)
{
    public NetworkProfile Profile { get; } = profile;

    public string Name => Profile.Name;

    public string Description => Profile.Description;

    public string Summary { get; } = Describe.Settings(profile.Ipv4, profile.Dns);

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Name;

    public bool Matches(string search) =>
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            Name.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || Description.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || Summary.Contains(word, StringComparison.CurrentCultureIgnoreCase));
}
