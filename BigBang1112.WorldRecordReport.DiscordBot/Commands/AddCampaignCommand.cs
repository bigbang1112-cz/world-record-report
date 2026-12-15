using BigBang1112.DiscordBot;
using BigBang1112.DiscordBot.Attributes;
using BigBang1112.DiscordBot.Models;
using BigBang1112.WorldRecordReportLib.Services;
using Discord;
using Discord.WebSocket;

namespace BigBang1112.WorldRecordReport.DiscordBot.Commands;

[DiscordBotCommand("addcampaign", "Adds TM2020 campaign to the map set.")]
public class AddCampaignCommand : DiscordBotCommand
{
    private readonly CustomCampaignImportService _importService;

    [DiscordBotCommandOption("clubid", ApplicationCommandOptionType.Integer, "Club ID.", IsRequired = true)]
    public long ClubId { get; set; }

    [DiscordBotCommandOption("campaignid", ApplicationCommandOptionType.Integer, "Campaign ID.", IsRequired = true)]
    public long CampaignId { get; set; }

    public AddCampaignCommand(DiscordBotService discordBotService, CustomCampaignImportService importService) : base(discordBotService)
    {
        _importService = importService;
    }

    public override async Task<DiscordBotMessage> ExecuteAsync(SocketInteraction slashCommand, Deferer deferer)
    {
        await deferer.DeferAsync(ephemeral: true);

        await _importService.ImportAsync((int)ClubId, (int)CampaignId, asClubCampaign: false);

        return new DiscordBotMessage("Campaign added.");
    }
}
