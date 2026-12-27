using PdaStudio.Text;
using System.IO;
using System.Windows;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>The assistant on the page "Map Creator": a description becomes settings, shown before anything happens.</summary>
public partial class MainWindow
{
    private Proposal? _proposal;

    private void OnPropose(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AskText.Text)) { _ = ShowError(L.T("Beschreib zuerst in ein paar Worten, welche Karte du möchtest.")); return; }
        Try(() =>
        {
            _proposal = Assistant.Read(AskText.Text, ReadSettings());
            var p = _proposal;
            ProposalUnderstood.Text = p.Understood.Count > 0 ? "• " + string.Join("\n• ", p.Understood)
                : L.T("Darin habe ich nichts erkannt, was sich einstellen lässt.");
            var notes = p.Notes.ToList();
            if (p.Unknown.Count > 0) notes.Add(L.T("Nicht verstanden: ") + string.Join(" · ", p.Unknown.Select(u => $"„{u}“")));
            ProposalNotes.Text = string.Join("\n", notes);
            ProposalNotes.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ProposalRest.Visibility = ProposalMake.Visibility = ProposalTake.Visibility = p.Understood.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ProposalBox.Visibility = Visibility.Visible;
            ProposalBox.BringIntoView();
        });
    }

    /// <summary>Puts the proposal into the choices below, where it can still be changed.</summary>
    private void TakeProposal()
    {
        if (_proposal is not { } p) return;
        var s = p.Settings;
        GenSeed.Text = s.Seed.ToString();
        Select(GenSize, s.Size);
        Select(GenLandscape, s.Landscape);
        Select(GenWaters, s.Waters);
        Select(GenFarming, s.Agriculture);
        Select(GenPlaces, s.Settlements);
        Select(GenPlaceCount, s.Places);
        Select(GenFarms, s.Farms);
        Select(GenRoads, s.Roads);
        Select(GenWood, s.Woodland);
        Select(GenYards, s.Yards);
        if (p.Style is not null && GenStyle.Items.Cast<string>().FirstOrDefault(n => n.Equals(p.Style, StringComparison.OrdinalIgnoreCase)) is { } style)
            GenStyle.SelectedItem = style;
        CloseProposal();
    }

    private void CloseProposal()
    {
        _proposal = null;
        ProposalBox.Visibility = Visibility.Collapsed;
    }

    private void OnTakeProposal(object sender, RoutedEventArgs e)
    {
        TakeProposal();
        Say(L.T("Übernommen. Unten kannst du noch ändern und dann erzeugen."));
    }

    private async void OnMakeProposal(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        TakeProposal();
        await Generate();
    }

    private void OnDropProposal(object sender, RoutedEventArgs e) => CloseProposal();
}
