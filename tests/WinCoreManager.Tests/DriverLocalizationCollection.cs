namespace WinCoreManager.Tests;

// Shared by benchmark and sensor tests that change the process-wide language.
[CollectionDefinition(DriverLocalizationCollection.Name, DisableParallelization = true)]
public sealed class DriverLocalizationCollection
{
    public const string Name = "Driver download localization";
}
