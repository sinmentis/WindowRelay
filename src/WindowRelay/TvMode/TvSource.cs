using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// What is being sent to the TV.
    /// </summary>
    enum TvSourceKind {
        /// <summary>A single window, made borderless and stretched over the TV display.
        /// Previewed by the remote's TV mirror.</summary>
        Window,

        /// <summary>The whole TV display (planned). The TV keeps being driven natively by
        /// Windows; the preview would need Windows.Graphics.Capture, since DWM thumbnails
        /// only exist for windows.</summary>
        Display
    }

    /// <summary>
    /// Content sent to the TV in TV mode. Abstracts how the content is placed on the TV,
    /// how it is previewed on the main screen and which processes' audio must follow it.
    /// </summary>
    /// <remarks>
    /// The TV itself is always an extended display driven by Windows at its native mode:
    /// sources never capture and re-render frames onto the TV, nor change display modes.
    /// </remarks>
    abstract class TvSource {

        protected TvSource(Screen tvScreen) {
            TvScreen = tvScreen ?? throw new ArgumentNullException(nameof(tvScreen));
        }

        public abstract TvSourceKind Kind { get; }

        /// <summary>The display acting as TV.</summary>
        public Screen TvScreen { get; private set; }

        /// <summary>Gets whether the source still exists (e.g. the window was not closed).</summary>
        public abstract bool IsAlive { get; }

        /// <summary>Moves the content onto the TV display.</summary>
        public abstract void PlaceOnTv();

        /// <summary>Undoes <see cref="PlaceOnTv"/>, optionally moving the source to a visible screen.</summary>
        public abstract bool RestorePlacement(Screen returnScreen = null);

        /// <summary>
        /// Gets the processes whose audio must currently play on the TV
        /// (i.e. those with content shown on the TV display right now).
        /// </summary>
        public abstract IEnumerable<int> GetAudioProcessIds();

        /// <summary>Gets whether a screen is the TV display.</summary>
        public bool IsTvScreen(Screen screen) {
            return screen != null && string.Equals(screen.DeviceName, TvScreen.DeviceName, StringComparison.OrdinalIgnoreCase);
        }

    }

}
