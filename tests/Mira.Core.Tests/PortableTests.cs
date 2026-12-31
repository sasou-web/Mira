/// <summary>
/// Every check that needs neither WPF nor Windows: Mira.Core, the window's update code (UpdateApplier, Updater), the
/// Jellyfin plugin's web files and the Mac profile. Run on Linux by Mira.Core.Tests, and on Windows by Mira.Tests with
/// the checks of the Windows app.
/// </summary>
internal static class PortableTests
{
    public static async Task RunAsync(TestRun run)
    {
        await ConnectionTests.RunAsync(run);
        await LibraryTests.RunAsync(run);
        await RequestTests.RunAsync(run);
        await SyncTests.RunAsync(run);
        await PlayerTests.RunAsync(run);
        await PlayerSafetyTests.RunAsync(run);
        await EngineReuseTests.RunAsync(run);
        await StreamTests.RunAsync(run);
        await PhoneTests.RunAsync(run);
        await ExtensionUpkeepTests.RunAsync(run);
        await JellyfinCareTests.RunAsync(run);
        await MetadataBesideTests.RunAsync(run);
        await RescueCatalogTests.RunAsync(run);
        await FileChecksTests.RunAsync(run);
        await DiskHealthTests.RunAsync(run);
        await ServerMigrationTests.RunAsync(run);
        await TorLinkTests.RunAsync(run);
        await PackTests.RunAsync(run);
        await RemoteDownloadTests.RunAsync(run);
        await BoardTests.RunAsync(run);
        await SearchSourceTests.RunAsync(run);
        await QBittorrentTests.RunAsync(run);
        await SeriesFollowingTests.RunAsync(run);
        await MenuFitTests.RunAsync(run);
        await MissingDownloadTests.RunAsync(run);
        await MagnetLinkTests.RunAsync(run);
        await WatchNowTests.RunAsync(run);
        await ArrivingSeriesTests.RunAsync(run);
        await LivePlayTests.RunAsync(run);
        await CollectionShelfTests.RunAsync(run);
        await StartTests.RunAsync(run);
        await DiscoverTests.RunAsync(run);
        await AnimeListsTests.RunAsync(run);
        await AnimeAppsTests.RunAsync(run);
        await SeriesExtrasTests.RunAsync(run);
        await UpgradeTests.RunAsync(run);
        await SubtitleTests.RunAsync(run);
        await NewSubtitlesTests.RunAsync(run);
        await SubtitleExtractsTests.RunAsync(run);
        await GuestTests.RunAsync(run);
        await ServerSecretsTests.RunAsync(run);
        await HeldFileTests.RunAsync(run);
        await HomeTests.RunAsync(run);
        await HomeTailnetTests.RunAsync(run);
        await FriendInviteTests.RunAsync(run);
        await FamilyTests.RunAsync(run);
        await SecurityTests.RunAsync(run);
        await ExposureTests.RunAsync(run);
        await GuestLinkTests.RunAsync(run);
        await TailnetTests.RunAsync(run);
        await TailnetProcessTests.RunAsync(run);
        await BuiltInTailnetTests.RunAsync(run);
        await UpdateTests.RunAsync(run);
        await TailnetExecutableTests.RunAsync(run);
        await LanguageTests.RunAsync(run);
        await DiagnosticsTests.RunAsync(run);
        await PrivacyTests.RunAsync(run);
        await TrailerTests.RunAsync(run);
        await DiscordTests.RunAsync(run);
        await MoviePartTests.RunAsync(run);
        await RemoteTests.RunAsync(run);
        await AccessibilityTests.RunAsync(run.Test);
        await DesignTokenTests.RunAsync(run.Test);
        await CouchTests.RunAsync(run.Test);
        await FilmFrontTests.RunAsync(run.Test);
        await SeriesFrontTests.RunAsync(run.Test);
        await SummaryCardTests.RunAsync(run.Test);
        await HomeFrontTests.RunAsync(run.Test);
        await PageCrossingTests.RunAsync(run.Test);
        await TitleOpeningTests.RunAsync(run.Test);
        await HouseLightsTests.RunAsync(run.Test);
        await SurpriseWallTests.RunAsync(run.Test);
        await ReminderTests.RunAsync(run.Test);
        await TrayMenuTests.RunAsync(run.Test);
        await SignInStartTests.RunAsync(run.Test);
        await LeavingTests.RunAsync(run.Test);
        await InstallerTests.RunAsync(run.Test);
        await UnelevatedTests.RunAsync(run.Test);
        await SupplyChainTests.RunAsync(run.Test, run.Root);
    }
}
