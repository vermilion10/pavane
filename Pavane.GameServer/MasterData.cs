using System.Text.Json;

namespace Pavane.GameServer;

public sealed record OpenCharacter(long Id, int Rarity, long Rank, long Grade);

public sealed record StoryChapter(long Id, long Chapter, long Section);

public sealed class MasterData
{
    private const long StarterCharacterId = 101000001;

    public IReadOnlyList<OpenCharacter> OpenCharacters { get; private init; } = [];
    public IReadOnlyList<StoryChapter> Chapters { get; private init; } = [];
    public IReadOnlyList<long> TutorialFeatureIds { get; private init; } = [];
    public long MaxPlayerExp { get; private init; }
    public IReadOnlyList<long> TargetIds { get; private init; } = [];

    public static MasterData Load(string? directory, ILogger log)
    {
        if (string.IsNullOrEmpty(directory) || !File.Exists(Path.Combine(directory, "BattleCharacterMaster.json")))
        {
            log.LogWarning("Master data not found (set PAVANE_MASTERDATA_DIR); using the starter character only");
            return new MasterData { OpenCharacters = [new OpenCharacter(StarterCharacterId, 3, 1, 1)] };
        }

        var characters = Rows(directory, "BattleCharacterMaster")
            .Where(row => row.GetProperty("isOpen").GetInt32() == 1)
            .Select(row => new OpenCharacter(
                row.GetProperty("id").GetInt64(),
                row.GetProperty("rarity").GetInt32(),
                row.GetProperty("initialRank").GetInt64(),
                row.GetProperty("initialGrade").GetInt64()))
            .OrderBy(character => character.Id != StarterCharacterId)
            .ThenBy(character => character.Id)
            .ToList();

        var chapters = Rows(directory, "ChapterMaster")
            .Select(row => new StoryChapter(
                row.GetProperty("id").GetInt64(),
                row.GetProperty("chapter").GetInt64(),
                row.GetProperty("section").GetInt64()))
            .ToList();

        var tutorialFeatures = Rows(directory, "TutorialMaster").Select(row => row.GetProperty("groupId").GetInt64())
            .Concat(Rows(directory, "TutorialFunctionMaster").Select(row => row.GetProperty("id").GetInt64()))
            .Where(id => id > 0)
            .Distinct()
            .Order()
            .ToList();

        var maxExp = Rows(directory, "PlayerLevelMaster").Max(row => row.GetProperty("exp").GetInt64());

        log.LogInformation("Loaded {Characters} open characters, {Chapters} chapters, {Tutorials} tutorial features from {Directory}",
            characters.Count, chapters.Count, tutorialFeatures.Count, directory);

        return new MasterData
        {
            OpenCharacters = characters,
            Chapters = chapters,
            TutorialFeatureIds = tutorialFeatures,
            MaxPlayerExp = maxExp,
            TargetIds = Rows(directory, "TargetMaster").Select(row => row.GetProperty("id").GetInt64()).ToList(),
        };
    }

    private static List<JsonElement> Rows(string directory, string table)
    {
        using var stream = File.OpenRead(Path.Combine(directory, table + ".json"));
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.EnumerateArray().Select(row => row.Clone()).ToList();
    }
}
