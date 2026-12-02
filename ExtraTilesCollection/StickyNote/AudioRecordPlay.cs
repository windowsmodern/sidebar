using System;
using System.ComponentModel;
using System.IO;
using System.Timers;
using NAudio.Wave;

namespace WindowsModern.StickyNote
{
	public enum AudioPlayState
	{
		Stopped,
		Recording,
		Playing,
		Paused
	}
	public enum AudioMode
	{
		None,
		Record,
		Play
	}

	public class AudioRecordPlay: INotifyPropertyChanged, IDisposable
	{
		private WaveInEvent _waveIn;
		private MemoryStream _audioStream;
		private WaveFileWriter _waveWriter;
		private WaveOutEvent _waveOut;
		private WaveFileReader _waveReader;
		private Timer _timer;
		private readonly object _lockObj = new object ();
		private AudioPlayState _state = AudioPlayState.Stopped;
		private TimeSpan _totalLength;
		private TimeSpan _currentPosition;
		private byte [] _recordedAudio;
		private bool _isRecordingSupported;

		public AudioPlayState State
		{
			get { return _state; }
			private set
			{
				lock (_lockObj)
				{
					if (_state != value)
					{
						_state = value;
						OnPropertyChanged ();
						OnPropertyChanged (nameof (AudioMode));
						OnStatusChanged ();
					}
				}
			}
		}

		public AudioMode AudioMode
		{
			get
			{
				if (State == AudioPlayState.Recording || (State == AudioPlayState.Paused && _waveIn != null)) return AudioMode.Record;
				if (State == AudioPlayState.Playing || (State == AudioPlayState.Paused && _waveOut != null)) return AudioMode.Play;
				return AudioMode.None;
			}
		}

		public TimeSpan TotalLength
		{
			get { return _totalLength; }
			private set
			{
				if (_totalLength != value)
				{
					_totalLength = value;
					OnPropertyChanged ();
				}
			}
		}

		public TimeSpan CurrentPosition
		{
			get { return _currentPosition; }
			private set
			{
				if (_currentPosition != value)
				{
					_currentPosition = value;
					OnPropertyChanged ();
					OnPositionChanged ();
				}
			}
		}

		public byte [] RecordedAudio
		{
			get { return _recordedAudio; }
			set
			{
				_recordedAudio = value;
				if (value != null && value.Length > 0)
				{
					try
					{
						using (MemoryStream ms = new MemoryStream (value))
						{
							using (WaveFileReader reader = new WaveFileReader (ms))
							{
								TotalLength = reader.TotalTime;
							}
						}
					}
					catch
					{
						TotalLength = TimeSpan.Zero;
					}
				}
				else
				{
					TotalLength = TimeSpan.Zero;
					CurrentPosition = TimeSpan.Zero;
				}
			}
		}

		public bool IsRecordingSupported
		{
			get { return _isRecordingSupported; }
			private set
			{
				if (_isRecordingSupported != value)
				{
					_isRecordingSupported = value;
					OnPropertyChanged ();
				}
			}
		}

		public event PropertyChangedEventHandler PropertyChanged;
		public event EventHandler StatusChanged;
		public event EventHandler PositionChanged;

		public AudioRecordPlay ()
		{
			_timer = new Timer (100);
			_timer.Elapsed += Timer_Elapsed;
			try
			{
				IsRecordingSupported = WaveInEvent.DeviceCount > 0;
			}
			catch
			{
				IsRecordingSupported = false;
			}
		}

		public void StartRecording ()
		{
			lock (_lockObj)
			{
				if (!IsRecordingSupported) return;
				if (State == AudioPlayState.Recording) return;

				// 关键修复 1：优先判断是否为录音暂停的恢复
				if (State == AudioPlayState.Paused && _waveIn != null)
				{
					State = AudioPlayState.Recording;
					_timer.Start ();
					return;
				}

				StopPlayingInternal ();
				StopRecordingInternal ();

				var format = new WaveFormat (16000, 16, 1);
				_audioStream = new MemoryStream ();
				_waveWriter = new WaveFileWriter (_audioStream, format);
				_waveIn = new WaveInEvent { WaveFormat = format };
				_waveIn.DataAvailable += WaveIn_DataAvailable;
				_waveIn.RecordingStopped += WaveIn_RecordingStopped;
				TotalLength = TimeSpan.Zero;
				CurrentPosition = TimeSpan.Zero;
				_waveIn.StartRecording ();
				State = AudioPlayState.Recording;
				_timer.Start ();
			}
		}

		public void PauseRecording ()
		{
			lock (_lockObj)
			{
				if (State != AudioPlayState.Recording) return;
				State = AudioPlayState.Paused;
				_timer.Stop ();
			}
		}

		public void StopRecording ()
		{
			lock (_lockObj)
			{
				StopRecordingInternal ();
			}
		}

		private void StopRecordingInternal ()
		{
			if (State != AudioPlayState.Recording && State != AudioPlayState.Paused) return;
			_timer.Stop ();

			if (_waveIn != null)
			{
				try
				{
					_waveIn.DataAvailable -= WaveIn_DataAvailable;
					_waveIn.RecordingStopped -= WaveIn_RecordingStopped;
					_waveIn.StopRecording ();
				}
				catch { }
				finally
				{
					_waveIn.Dispose ();
					_waveIn = null;
				}
			}

			if (_waveWriter != null)
			{
				try
				{
					_waveWriter.Flush ();
				}
				catch { }
				finally
				{
					_waveWriter.Dispose ();
					_waveWriter = null;
				}
			}

			if (_audioStream != null)
			{
				RecordedAudio = _audioStream.ToArray ();
				_audioStream.Dispose ();
				_audioStream = null;
			}
			State = AudioPlayState.Stopped;
			CurrentPosition = TimeSpan.Zero;
		}

		public void StartPlaying ()
		{
			lock (_lockObj)
			{
				if (State == AudioPlayState.Playing) return;
				if (RecordedAudio == null || RecordedAudio.Length == 0) return;

				if (State == AudioPlayState.Paused && _waveOut != null && _waveReader != null)
				{
					_waveOut.Play ();
					State = AudioPlayState.Playing;
					_timer.Start ();
					return;
				}

				StopPlayingInternal ();
				StopRecordingInternal (); // 确保如果是在录音暂停时点播放，不会残留录音数据

				MemoryStream ms = new MemoryStream (RecordedAudio);
				_waveReader = new WaveFileReader (ms);
				_waveOut = new WaveOutEvent ();
				_waveOut.Init (_waveReader);
				_waveOut.PlaybackStopped += WaveOut_PlaybackStopped;
				_waveReader.CurrentTime = CurrentPosition;
				_waveOut.Play ();
				State = AudioPlayState.Playing;
				_timer.Start ();
			}
		}

		public void PausePlaying ()
		{
			lock (_lockObj)
			{
				if (State != AudioPlayState.Playing) return;
				_timer.Stop ();
				_waveOut?.Pause ();
				State = AudioPlayState.Paused;
			}
		}

		public void StopPlaying ()
		{
			lock (_lockObj)
			{
				StopPlayingInternal ();
			}
		}

		private void StopPlayingInternal ()
		{
			if (State != AudioPlayState.Playing && State != AudioPlayState.Paused) return;
			_timer.Stop ();

			// 关键修复 2：如果当前是录音暂停阶段，不要把整体状态置为 Stopped，也不要归零位置
			bool isRecordingPaused = State == AudioPlayState.Paused && _waveIn != null;

			if (_waveOut != null)
			{
				try
				{
					_waveOut.PlaybackStopped -= WaveOut_PlaybackStopped;
					_waveOut.Stop ();
				}
				catch { }
				finally
				{
					_waveOut.Dispose ();
					_waveOut = null;
				}
			}
			if (_waveReader != null)
			{
				_waveReader.Dispose ();
				_waveReader = null;
			}

			if (!isRecordingPaused)
			{
				State = AudioPlayState.Stopped;
				CurrentPosition = TimeSpan.Zero;
			}
		}

		public void ChangePlayPosition (TimeSpan newValue)
		{
			lock (_lockObj)
			{
				if (RecordedAudio == null || RecordedAudio.Length == 0) return;
				if (newValue < TimeSpan.Zero) newValue = TimeSpan.Zero;
				if (newValue > TotalLength) newValue = TotalLength;

				// 记录当前是否处于播放状态
				bool wasPlaying = State == AudioPlayState.Playing;

				// 1. 手动强制销毁旧的音频流，以清空底层音频驱动的缓冲区
				if (_waveOut != null)
				{
					_waveOut.PlaybackStopped -= WaveOut_PlaybackStopped;
					_waveOut.Stop ();
					_waveOut.Dispose ();
					_waveOut = null;
				}
				if (_waveReader != null)
				{
					_waveReader.Dispose ();
					_waveReader = null;
				}

				// 2. 将新位置写入 CurrentPosition，并临时把状态设为 Stopped
				CurrentPosition = newValue;
				State = AudioPlayState.Stopped;

				// 3. 如果之前在播放，立刻从新位置恢复播放
				if (wasPlaying)
				{
					StartPlaying ();
				}
				else
				{
					// 如果是在暂停或停止状态下拖拽，只需要触发一次位置更新事件，更新 UI 进度条
					OnPositionChanged ();
				}
			}
		}

		private void WaveIn_DataAvailable (object sender, WaveInEventArgs e)
		{
			lock (_lockObj)
			{
				if (State == AudioPlayState.Recording && _waveWriter != null)
				{
					try
					{
						_waveWriter.Write (e.Buffer, 0, e.BytesRecorded);
					}
					catch (ObjectDisposedException) { }
					catch (Exception) { }
				}
			}
		}

		private void WaveIn_RecordingStopped (object sender, StoppedEventArgs e)
		{
			if (e.Exception != null)
			{
				StopRecording ();
			}
		}

		private void WaveOut_PlaybackStopped (object sender, StoppedEventArgs e)
		{
			lock (_lockObj)
			{
				if (State == AudioPlayState.Playing)
				{
					StopPlayingInternal ();
				}
			}
		}

		private void Timer_Elapsed (object sender, ElapsedEventArgs e)
		{
			lock (_lockObj)
			{
				try
				{
					if (State == AudioPlayState.Recording && _audioStream != null)
					{
						TotalLength = TimeSpan.FromSeconds ((double)_audioStream.Length / 32000.0);
						CurrentPosition = TotalLength;
					}
					else if (State == AudioPlayState.Playing && _waveReader != null)
					{
						CurrentPosition = _waveReader.CurrentTime;
					}
				}
				catch (ObjectDisposedException)
				{
					_timer.Stop ();
				}
				catch (Exception)
				{
					_timer.Stop ();
				}
			}
		}

		protected virtual void OnPropertyChanged ([System.Runtime.CompilerServices.CallerMemberName] string propertyName = null)
		{
			PropertyChangedEventHandler handler = PropertyChanged;
			if (handler != null) handler (this, new PropertyChangedEventArgs (propertyName));
		}

		protected virtual void OnStatusChanged ()
		{
			EventHandler handler = StatusChanged;
			if (handler != null) handler (this, EventArgs.Empty);
		}

		protected virtual void OnPositionChanged ()
		{
			EventHandler handler = PositionChanged;
			if (handler != null) handler (this, EventArgs.Empty);
		}

		public void Dispose ()
		{
			lock (_lockObj)
			{
				if (_timer != null)
				{
					_timer.Elapsed -= Timer_Elapsed;
					_timer.Dispose ();
					_timer = null;
				}
				StopRecordingInternal ();
				StopPlayingInternal ();
				PropertyChanged = null;
				StatusChanged = null;
				PositionChanged = null;
			}
		}
	}
}