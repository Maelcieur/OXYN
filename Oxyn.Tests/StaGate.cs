namespace Oxyn.Tests;

/// <summary>
/// Verrou commun à tous les tests qui ouvrent un fil STA WPF. WPF charge les ressources BAML (Application.LoadComponent, dictionnaires,
/// fenêtres) à travers un paquet partagé par tout le processus (System.IO.Packaging) qui n'est pas sûr entre plusieurs fils : en
/// production il n'y a qu'un fil d'interface, mais xUnit en lançait plusieurs ensemble (« Operations that change non-concurrent
/// collections… », index hors limites, voire plantage du processus). Les tests WPF passent donc l'un après l'autre ; les autres restent parallèles.
/// </summary>
internal static class StaGate
{
    internal static readonly object Lock = new();
}
