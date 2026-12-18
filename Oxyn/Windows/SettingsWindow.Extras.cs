using Oxyn.Infrastructure;
using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Oxyn;

/// <summary>Personnalisation des modules : ville de la météo, couleurs de l'horloge à cases et des courbes de températures.</summary>
public partial class SettingsWindow
{
    private void InitExtraWidgets()
    {
        // Réglages globaux (pas l'apparence du module) : contexte propre, qui remplace celui de l'éditeur.
        TemperatureCard.DataContext = _widgetManager.Config.WidgetExtras;
        SensorBarsCard.DataContext = _widgetManager.Config.SensorBars;
        WeatherCityBox.Text = _widgetManager.Config.Weather.City;
        ShowWeatherStatus();
    }

    private void ShowWeatherStatus()
    {
        var weather = _widgetManager.Config.Weather;
        WeatherStatusText.Text = string.IsNullOrWhiteSpace(weather.City)
            ? "Aucune ville choisie."
            : _widgetManager.Weather.Error ?? (string.IsNullOrEmpty(weather.Place) ? "" : $"Ville trouvée : {weather.Place}");
    }

    private void WeatherCityBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        WeatherSearch_Click(sender, e);
    }

    private void WeatherSearch_Click(object sender, RoutedEventArgs e) => SafeAsync.Run(() => WeatherSearch_ClickAsync(sender, e), "Paramètres : WeatherSearch_Click");


    private bool _weatherPlaceUpdating;

    /// <summary>
    /// Cherche les villes de ce nom : une seule est retenue tout de suite ; plusieurs sont proposées dans une liste déroulante
    /// (la région distingue les homonymes) et la lecture se fait au choix.
    /// </summary>
    private async Task WeatherSearch_ClickAsync(object sender, RoutedEventArgs e)
    {
        WeatherStatusText.Text = "Recherche…";
        WeatherPlaceRow.Visibility = Visibility.Collapsed;
        try
        {
            var places = await Services.WeatherService.SearchPlacesAsync(WeatherCityBox.Text);
            if (places.Count == 0)
            {
                WeatherStatusText.Text = string.IsNullOrWhiteSpace(WeatherCityBox.Text) ? "Saisis le nom d'une ville." : $"Ville « {WeatherCityBox.Text.Trim()} » introuvable.";
                return;
            }
            if (places.Count == 1)
            {
                await _widgetManager.Weather.SetPlaceAsync(places[0]);
                ShowWeatherStatus();
                return;
            }
            _weatherPlaceUpdating = true;
            WeatherPlaceBox.ItemsSource = places;
            WeatherPlaceBox.SelectedIndex = -1;
            _weatherPlaceUpdating = false;
            WeatherPlaceRow.Visibility = Visibility.Visible;
            WeatherStatusText.Text = $"{places.Count} villes trouvées : choisis la bonne dans la liste.";
            WeatherPlaceBox.IsDropDownOpen = true;
        }
        catch (Exception ex)
        {
            Infrastructure.Log.Warn("Météo : recherche de la ville impossible", ex);
            WeatherStatusText.Text = "Recherche impossible (pas de connexion ?).";
        }
    }

    private void WeatherPlaceBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_weatherPlaceUpdating || WeatherPlaceBox.SelectedItem is not Services.WeatherPlace place) return;
        SafeAsync.Run(async () =>
        {
            WeatherStatusText.Text = "Lecture de la météo…";
            await _widgetManager.Weather.SetPlaceAsync(place);
            WeatherCityBox.Text = place.Name;
            ShowWeatherStatus();
        }, "Paramètres : choix de la ville");
    }
}
