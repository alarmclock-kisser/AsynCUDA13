namespace AsynCUDA13.Shared.Options
{
    /// <summary>
    /// Konfigurationsoptionen für das CAD-Rendering (Section "Cad" in appsettings.json).
    /// Der Benutzer kann den Echtzeitmodus in der Oberfläche überschreiben; die Werte hier
    /// dienen als Standard, solange keine lokale Überschreibung im Browser gespeichert ist.
    /// </summary>
    public sealed class CadRenderOptions
    {
        /// <summary>
        /// false: ein Bild am Ende der Kamerabewegung (Debounce).
        /// true: asynchrones Rendering während der Bewegung mit maximal erreichbarer Bildrate.
        /// </summary>
        public bool RealtimeRendering { get; set; }

        /// <summary>
        /// Wartezeit in Millisekunden bis zum Rendern, wenn die Kamera nicht bewegt wird.
        /// </summary>
        public int SettledDebounceMilliseconds { get; set; } = 70;

        /// <summary>
        /// Zusätzliche Wartezeit im Echtzeitmodus. 0 bedeutet: nächster Animationsframe.
        /// </summary>
        public int RealtimeDebounceMilliseconds { get; set; }
    }
}
