using System.Windows;

namespace DiceChaosDisplay.Views;

public enum CampaignPromptChoice
{
    Cancel,
    SaveAndContinue,
    DiscardAndContinue
}

public partial class CampaignPromptDialog : Window
{
    public CampaignPromptChoice Choice { get; private set; } = CampaignPromptChoice.Cancel;
    public bool IsSaveOptionVisible => SaveButton.Visibility == Visibility.Visible;

    public CampaignPromptDialog(
        string title,
        string headline,
        string body,
        bool showSaveOption,
        string saveButtonLabel = "💾 Save & Exit",
        string discardButtonLabel = "Exit Without Saving",
        string cancelButtonLabel = "Cancel",
        bool usePositivePrimaryStyle = false)
    {
        InitializeComponent();

        Title = title;
        HeadlineText.Text = headline;
        BodyText.Text = body;
        CancelButton.Content = cancelButtonLabel;
        DiscardButton.Content = discardButtonLabel;

        if (showSaveOption)
        {
            SaveButton.Content = saveButtonLabel;
            SaveButton.Visibility = Visibility.Visible;
            SaveButton.IsDefault = true;
            DiscardButton.IsDefault = false;
        }
        else
        {
            SaveButton.Visibility = Visibility.Collapsed;
            SaveButton.IsDefault = false;
            DiscardButton.IsDefault = true;
            DiscardButton.Margin = new Thickness(0);

            if (usePositivePrimaryStyle)
            {
                DiscardButton.Background = SaveButton.Background;
                DiscardButton.BorderBrush = SaveButton.BorderBrush;
                DiscardButton.Foreground = SaveButton.Foreground;
                DiscardButton.FontWeight = FontWeights.Bold;
            }
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Choice = CampaignPromptChoice.SaveAndContinue;
        DialogResult = true;
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        Choice = CampaignPromptChoice.DiscardAndContinue;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Choice = CampaignPromptChoice.Cancel;
        DialogResult = false;
    }
}
