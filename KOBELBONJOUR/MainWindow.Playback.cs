using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace KOBELBONJOUR
{
    public partial class MainWindow
    {
        private readonly DispatcherTimer playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private List<LibrarySound> visibleTracks = new List<LibrarySound>();
        private LibrarySound currentTrack;
        private MediaPlayer playback;
        private bool openingTrack;
        private bool playing;
        private bool updatingPosition;

        private void InitializePlayback()
        {
            playbackTimer.Tick += (_, __) => UpdatePosition();
            volume.ValueChanged += (_, __) =>
            {
                if (playback != null)
                    playback.Volume = volume.Value;
            };
            track_position.ValueChanged += (_, args) =>
            {
                if (!updatingPosition && track_position.IsEnabled && playback != null)
                {
                    playback.Position = TimeSpan.FromSeconds(args.NewValue);
                    UpdateTrackTime(playback.Position);
                }
            };
            Closed += (_, __) => ClosePlayback();
            UpdatePlaybackButtons();
        }

        private void OpenTrack(LibrarySound track)
        {
            ClosePlayback();
            currentTrack = track;
            track_title.Text = track.Clip.GetName();
            track_title.ToolTip = track.Clip.GetPath();

            var player = new MediaPlayer { Volume = volume.Value };
            playback = player;
            openingTrack = true;
            player.MediaOpened += (_, __) =>
            {
                if (player != playback)
                    return;
                openingTrack = false;
                if (player.NaturalDuration.HasTimeSpan && player.NaturalDuration.TimeSpan > TimeSpan.Zero)
                {
                    track_position.Maximum = player.NaturalDuration.TimeSpan.TotalSeconds;
                    track_position.IsEnabled = true;
                }
                StartPlayback();
            };
            player.MediaEnded += (_, __) =>
            {
                if (player == playback)
                    StopPlayback();
            };
            player.MediaFailed += (_, args) =>
            {
                if (player != playback)
                    return;
                ClosePlayback();
                track_title.Text = $"Impossible de lire « {track.Clip.GetName()} »";
                track_title.ToolTip = args.ErrorException?.Message;
                UpdatePlaybackButtons();
            };
            player.Open(new Uri(track.Clip.GetPath(), UriKind.Absolute));
            UpdatePlaybackButtons();
        }

        private void ClosePlayback()
        {
            MediaPlayer previous = playback;
            playback = null;
            previous?.Close();
            openingTrack = false;
            playing = false;
            playbackTimer.Stop();
            track_position.IsEnabled = false;
            track_position.Value = 0;
            track_position.Maximum = 1;
            UpdateTrackTime(TimeSpan.Zero);
        }

        private void StartPlayback()
        {
            playback.Play();
            playing = true;
            playbackTimer.Start();
            UpdatePosition();
            UpdatePlaybackButtons();
        }

        private void PlayPause(object sender, RoutedEventArgs e)
        {
            if (playback == null)
            {
                LibrarySound track = currentTrack ?? GetAdjacentTrack(1);
                if (track != null)
                    OpenTrack(track);
            }
            else if (playing)
            {
                playback.Pause();
                playing = false;
                playbackTimer.Stop();
                UpdatePosition();
                UpdatePlaybackButtons();
            }
            else if (!openingTrack)
            {
                StartPlayback();
            }
        }

        private void StopTrack(object sender, RoutedEventArgs e) => StopPlayback();

        private void StopPlayback()
        {
            if (openingTrack)
                ClosePlayback();
            else if (playback != null)
            {
                playback.Stop();
                playback.Position = TimeSpan.Zero;
                playing = false;
                playbackTimer.Stop();
                UpdatePosition();
            }
            UpdatePlaybackButtons();
        }

        private LibrarySound GetAdjacentTrack(int direction)
        {
            int index = visibleTracks.IndexOf(currentTrack);
            int target = index >= 0 ? index + direction : direction > 0 ? 0 : visibleTracks.Count - 1;
            return target >= 0 && target < visibleTracks.Count ? visibleTracks[target] : null;
        }

        private void PreviousTrack(object sender, RoutedEventArgs e) => MoveTrack(-1);
        private void NextTrack(object sender, RoutedEventArgs e) => MoveTrack(1);

        private void MoveTrack(int direction)
        {
            LibrarySound track = GetAdjacentTrack(direction);
            if (track != null)
                OpenTrack(track);
        }

        private void UpdatePlaybackButtons()
        {
            previous_track.IsEnabled = GetAdjacentTrack(-1) != null;
            next_track.IsEnabled = GetAdjacentTrack(1) != null;
            play_pause.IsEnabled = !openingTrack && (currentTrack != null || visibleTracks.Count > 0);
            play_pause.Content = playing ? "Pause" : "Lecture";
            stop_track.IsEnabled = playback != null;
        }

        private void UpdatePosition()
        {
            TimeSpan position = playback?.Position ?? TimeSpan.Zero;
            if (!track_position.IsMouseCaptureWithin || !playing)
            {
                updatingPosition = true;
                track_position.Value = position.TotalSeconds;
                updatingPosition = false;
            }
            UpdateTrackTime(position);
        }

        private void UpdateTrackTime(TimeSpan position)
        {
            TimeSpan duration = track_position.IsEnabled ? TimeSpan.FromSeconds(track_position.Maximum) : TimeSpan.Zero;
            track_time.Text = $"{FormatTrackTime(position)} / {FormatTrackTime(duration)}";
        }

        private static string FormatTrackTime(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }
}
