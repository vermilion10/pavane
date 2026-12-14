using Takasho.Schema.Score.PlayerApi;
using ChapterV1 = Takasho.Schema.Score.ResourceCn.Chapter.V1;
using CharacterV1 = Takasho.Schema.Score.ResourceCn.Character.V1;
using Rarity = Takasho.Schema.Takt.ResourceCn.MasterData.BattleCharacterMasters.V1.Rarity;
using PlayerV1 = Takasho.Schema.Score.ResourceCn.Player.V1;
using SystemV1 = Takasho.Schema.Score.ResourceCn.System.V1;
using TargetV1 = Takasho.Schema.Score.ResourceCn.Target.V1;

namespace Pavane.GameServer;

// builds the login responses the client fetches right after AuthorizeCnV1
// LoginV1 carries the whole player snapshot through its `common` (CommonResponse) field; we return a minimal, self-consistent starter profile so the client can leave the title and try to build the lobby.
// ShutdownV1 just tells the client the service is open (no charge/refund windows), which it polls on boot.
public static class LoginHandlers
{
    // TutorialManager treats any step above 12 as OpeningStep.Max, which skips the opening story and its ChapterMaster lookup
    private const long OpeningFinishedStep = 13;

    public static LoginV1.Types.Response Login(string playerId, MasterData masterData, LoginV1.Types.Request _)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var player = new PlayerV1.Player
        {
            PlayerId = playerId,
            PlayerShortId = playerId,
            Name = "Conductor",
            Exp = masterData.MaxPlayerExp,
            Stamina = 120,
            StaminaUpdatedTime = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        var common = new SystemV1.CommonResponse
        {
            Player = player,
            Wallet = new PlayerV1.PlayerWalletResponse(),
            TutorialInfo = new PlayerV1.PlayerTutorialInfo { PlayerId = playerId, Step = OpeningFinishedStep },
            PlayerPreference = new Takasho.Schema.CommonFeatureset.Resource.PlayerPreference.V1.PlayerPreference(),
        };

        common.TutorialInfo.FeatureIds.AddRange(masterData.TutorialFeatureIds);

        common.Chapters.AddRange(masterData.Chapters.Select(chapter => new ChapterV1.PlayerChapter
        {
            PlayerId = playerId,
            Chapter = chapter.Chapter,
            Section = chapter.Section,
            Status = ChapterV1.Status.Clear,
            CreatedAt = now,
            UpdatedAt = now,
        }));
        common.OpenedChapters.AddRange(masterData.Chapters.Select(chapter => chapter.Id));
        common.Targets.AddRange(FinishedTargets(playerId, masterData.TargetIds, now));

        common.BattleCharacters.AddRange(masterData.OpenCharacters.Select(character => new CharacterV1.PlayerBattleCharacter
        {
            PlayerId = playerId,
            BattleCharacterMasterId = character.Id,
            Rarity = (Rarity)character.Rarity,
            Rank = character.Rank,
            Grade = character.Grade,
            CreatedAt = now,
            UpdatedAt = now,
        }));

        return new LoginV1.Types.Response
        {
            IsNewPlayer = false,
            Common = common,
            System = BuildSystemInfo(now),
            H5AnnouncementUrl = "",
        };
    }

    public static IEnumerable<TargetV1.PlayerTarget> FinishedTargets(string playerId, IEnumerable<long> targetIds, long now) =>
        targetIds.Select(id => new TargetV1.PlayerTarget
        {
            PlayerId = playerId,
            TargetMasterId = id,
            Status = TargetV1.TargetStatus.Finish,
            ReceiveRewardsAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        });

    public static ShutdownV1.Types.Response Shutdown(string _, ShutdownV1.Types.Request __)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new ShutdownV1.Types.Response
        {
            ShutdownEnable = false,
            ChargeShutdownTime = 0,
            RefundStartTime = 0,
            ServerShutdownTime = 0,
            System = BuildSystemInfo(now),
        };
    }

    // no maintenance window, server clock = now, timezone UTC.
    private static SystemV1.SystemInfo BuildSystemInfo(long now) => new()
    {
        Maintenance = null,
        ServerTime = now,
        InGameAnnouncementUrl = "",
        ServerTimezone = 0,
    };
}
