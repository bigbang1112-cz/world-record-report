using BigBang1112.DiscordBot.Models;
using BigBang1112.WorldRecordReportLib.Data;
using BigBang1112.WorldRecordReportLib.Models.Db;
using Discord;
using Discord.WebSocket;

namespace BigBang1112.WorldRecordReportLib.TMWR.Commands;

public partial class CompareCommand
{
    [DiscordBotSubCommand("wrs", "Compare two world records with each other.")]
    public class Wrs : MapRelatedWithUidCommand
    {
        private readonly IWrUnitOfWork _wrUnitOfWork;

        [DiscordBotCommandOption("guid1", ApplicationCommandOptionType.String,
            "GUID of the world record to select for comparison.",
            IsRequired = true)]
        public string Guid1 { get; set; } = default!;

        public async Task<IEnumerable<string>> AutocompleteGuid1Async(string value)
        {
            return await _wrUnitOfWork.WorldRecords.GetAllGuidsLikeAsync(value);
        }

        [DiscordBotCommandOption("guid2", ApplicationCommandOptionType.String,
            "GUID of the world record to compare against the other record.",
            IsRequired = true)]
        public string Guid2 { get; set; } = default!;

        public async Task<IEnumerable<string>> AutocompleteGuid2Async(string value)
        {
            return await _wrUnitOfWork.WorldRecords.GetAllGuidsLikeAsync(value);
        }

        public Wrs(TmwrDiscordBotService tmwrDiscordBotService, IWrUnitOfWork wrUnitOfWork) : base(tmwrDiscordBotService, wrUnitOfWork)
        {
            _wrUnitOfWork = wrUnitOfWork;
        }

        protected override async Task BuildEmbedResponseAsync(MapModel map, EmbedBuilder builder)
        {
            builder.Footer.Text = $"{Guid1}\n{Guid2}\n{builder.Footer.Text}";

            var guid1 = new Guid(Guid1);
            var guid2 = new Guid(Guid2);

            var wr1 = await _wrUnitOfWork.WorldRecords.GetByGuidAsync(guid1);

            if (wr1 is null)
            {
                builder.Title = "World record 1 not found.";
                return;
            }

            var wr2 = await _wrUnitOfWork.WorldRecords.GetByGuidAsync(guid2);

            if (wr2 is null)
            {
                builder.Title = "World record 2 not found.";
                return;
            }

            if (wr1.Map.MapUid != wr2.Map.MapUid)
            {
                builder.Title = "Maps of the world records don't match.";
                return;
            }

            builder.Title = "Record comparison";

            var isTMUF = map.Game.IsTMUF();
            var isStunts = map.IsStuntsMode();

            builder.Description = $"**` {wr1.GetTimeFormattedToGame()} `** by **{wr1.GetPlayerNicknameMdLink()}**\n" +
                                  $"**` {wr2.GetTimeFormattedToGame()} `** by **{wr2.GetPlayerNicknameMdLink()}**";

            var diff = wr1.Time - wr2.Time;
            var diffStr = isStunts
                ? diff.ToString()
                : (diff / 1000f).ToString(isTMUF ? "0.00" : "0.000");

            builder.AddField(isStunts ? "Score difference" : "Time difference", $"**` {(isStunts && diff > 0 ? "+" : "")}{diffStr} `**", inline: true);

            // Order of the GUIDs is arbitrary, so the span must not go negative
            var timeSpan = (wr1.PublishedOn - wr2.PublishedOn).Duration();

            builder.AddField("Time span between records", $"{(int)timeSpan.TotalDays} days, {timeSpan.Hours} hours, {timeSpan.Minutes} minutes");

            builder.AddField("Map", $"{map.GetMdLinkHumanized()} by {map.GetAuthorNicknameMdLink()}");
            builder.ThumbnailUrl = map.GetThumbnailUrl();
        }

        public override Task<DiscordBotMessage?> SelectMenuAsync(SocketMessageComponent messageComponent, Deferer deferrer)
        {
            var footerText = messageComponent.Message.Embeds.FirstOrDefault()?.Footer?.Text;

            if (footerText is null)
            {
                return Task.FromResult(default(DiscordBotMessage));
            }

            var ranks = footerText.Split('\n');

            if (ranks.Length < 2)
            {
                return Task.FromResult(default(DiscordBotMessage));
            }

            Guid1 = ranks[0];
            Guid2 = ranks[1];

            return base.SelectMenuAsync(messageComponent, deferrer);
        }
    }
}
