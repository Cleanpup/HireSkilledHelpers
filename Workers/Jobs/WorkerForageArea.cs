namespace HireSkilledHelpers.Workers;

internal readonly record struct WorkerForageArea(string LocationName, string EnglishDisplayName)
{
    public string DisplayName => WorkerText.Get("area.location." + this.LocationName, this.EnglishDisplayName);
}
