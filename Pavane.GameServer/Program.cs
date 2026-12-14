using Microsoft.AspNetCore.Server.Kestrel.Core;
using Pavane.Common;
using Pavane.GameServer;
using Takasho.Schema.CommonFeatureset.PlayerApi;
using Takasho.Schema.Score.PlayerApi;

const string SystemService = "takasho.schema.common_featureset.player_api.System";
const string LoginService = "takasho.schema.score.player_api.Login";
const string BattleCharacterService = "takasho.schema.score.player_api.BattleCharacter";
const string TargetService = "takasho.schema.score.player_api.Target";
const string GuestPlayerId = "10000001";

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args });
builder.Logging.InitTracing(LogLevel.Debug);
builder.Services.AddSingleton<RpcRouter>();
// the client's game channel defaults to a secure (TLS) gRPC connection
// set PAVANE_GAME_PFX to a CA-signed cert that covers 127.0.0.1 to serve HTTP/2 over TLS (no on-device frida needed to force cleartext), without it, fall back to cleartext h2c for the frida path
var gamePfx = Environment.GetEnvironmentVariable("PAVANE_GAME_PFX");
builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(5001, o =>
{
    o.Protocols = HttpProtocols.Http2;
    if (!string.IsNullOrEmpty(gamePfx) && File.Exists(gamePfx))
        o.UseHttps(System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(gamePfx, null));
}));

var app = builder.Build();

var router = app.Services.GetRequiredService<RpcRouter>();
var masterData = MasterData.Load(Environment.GetEnvironmentVariable("PAVANE_MASTERDATA_DIR"), app.Logger);
router.Map<SystemAuthorizeCnV1.Types.Request, SystemAuthorizeCnV1.Types.Response>(SystemService, "AuthorizeCnV1", request =>
{
    app.Logger.LogDebug("Authorize realm {Realm}", request.InitialRealmId);
    return new SystemAuthorizeCnV1.Types.Response { PlayerId = GuestPlayerId, SessionToken = "pavane-game-session" };
});

router.Map<LoginV1.Types.Request, LoginV1.Types.Response>(LoginService, "LoginV1", request =>
{
    app.Logger.LogDebug("LoginV1 for player {Player}", GuestPlayerId);
    return LoginHandlers.Login(GuestPlayerId, masterData, request);
});

router.Map<AvailableCharacterV1.Types.Request, AvailableCharacterV1.Types.Response>(BattleCharacterService, "GetAvailableCharacterV1", _ =>
{
    var response = new AvailableCharacterV1.Types.Response
    {
        System = new Takasho.Schema.Score.ResourceCn.System.V1.SystemInfo { ServerTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() },
    };
    response.AvailableCharacterIds.AddRange(masterData.OpenCharacters.Select(character => character.Id));
    return response;
});

router.Map<TargetRefreshTargetListV1.Types.Request, TargetRefreshTargetListV1.Types.Response>(TargetService, "RefreshTargetListV1", _ =>
{
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var response = new TargetRefreshTargetListV1.Types.Response { System = new Takasho.Schema.Score.ResourceCn.System.V1.SystemInfo { ServerTime = now } };
    response.PlayerTarget.AddRange(LoginHandlers.FinishedTargets(GuestPlayerId, masterData.TargetIds, now));
    return response;
});

router.Map<TargetUnlockTargetV1.Types.Request, TargetUnlockTargetV1.Types.Response>(TargetService, "UnlockTargetV1", request =>
{
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var response = new TargetUnlockTargetV1.Types.Response { System = new Takasho.Schema.Score.ResourceCn.System.V1.SystemInfo { ServerTime = now } };
    response.PlayerTarget.AddRange(LoginHandlers.FinishedTargets(GuestPlayerId, request.TargetMasterId, now));
    return response;
});

router.Map<TargetFinishTargetV1.Types.Request, TargetFinishTargetV1.Types.Response>(TargetService, "FinishTargetV1", request =>
{
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var response = new TargetFinishTargetV1.Types.Response { System = new Takasho.Schema.Score.ResourceCn.System.V1.SystemInfo { ServerTime = now } };
    response.PlayerTarget.AddRange(LoginHandlers.FinishedTargets(GuestPlayerId, request.TargetMasterId, now));
    return response;
});

router.Map<ShutdownV1.Types.Request, ShutdownV1.Types.Response>(LoginService, "ShutdownV1", request =>
{
    app.Logger.LogDebug("ShutdownV1");
    return LoginHandlers.Shutdown(GuestPlayerId, request);
});

app.Run(router.Handle);
app.Run();
