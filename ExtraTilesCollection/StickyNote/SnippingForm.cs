using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WindowsModern.StickyNote
{
	public class SnippingForm: Form
	{
		private SnipMethod _method;
		private Point _startPoint;
		private Rectangle _selectionRect;
		private bool _isDragging = false;
		private Bitmap _fullScreenImage;

		// 套索专用
		private List<Point> _lassoPoints = new List<Point> ();

		// 窗口截图专用
		private List<Rectangle> _visibleWindows = new List<Rectangle> ();
		private Rectangle _currentHoverWindow = Rectangle.Empty;

		public Bitmap CroppedImage { get; private set; }

		[DllImport ("user32.dll")]
		private static extern bool EnumWindows (EnumWindowsProc lpEnumFunc, IntPtr lParam);
		private delegate bool EnumWindowsProc (IntPtr hWnd, IntPtr lParam);
		[DllImport ("user32.dll")]
		private static extern bool IsWindowVisible (IntPtr hWnd);
		[DllImport ("user32.dll")]
		private static extern bool GetWindowRect (IntPtr hWnd, out RECT lpRect);

		[StructLayout (LayoutKind.Sequential)]
		public struct RECT { public int Left, Top, Right, Bottom; }

		public SnippingForm (SnipMethod method)
		{
			this._method = method;
			this.FormBorderStyle = FormBorderStyle.None;
			this.StartPosition = FormStartPosition.Manual;
			this.Bounds = Screen.PrimaryScreen.Bounds;
			this.TopMost = true;
			this.DoubleBuffered = true;
			this.Cursor = Cursors.Cross;

			// 1. 先截取纯净的全屏底图
			_fullScreenImage = new Bitmap (this.Bounds.Width, this.Bounds.Height, PixelFormat.Format32bppArgb);
			using (Graphics g = Graphics.FromImage (_fullScreenImage))
			{
				g.CopyFromScreen (this.Bounds.X, this.Bounds.Y, 0, 0, this.Bounds.Size, CopyPixelOperation.SourceCopy);
			}

			// 3. 如果是窗口截图，立刻记录当前所有可见窗口（防止后续窗口移动）
			if (method == SnipMethod.ActiveWindow)
			{
				EnumWindows ((hWnd, lParam) => {
					// 必须可见且不是最小化
					if (IsWindowVisible (hWnd))
					{
						RECT rect;
						if (GetWindowRect (hWnd, out rect))
						{
							int w = rect.Right - rect.Left;
							int h = rect.Bottom - rect.Top;
							// 过滤掉无面积的隐藏窗口
							if (w > 0 && h > 0)
							{
								_visibleWindows.Add (new Rectangle (rect.Left, rect.Top, w, h));
							}
						}
					}
					return true;
				}, IntPtr.Zero);
			}

			this.MouseDown += SnippingForm_MouseDown;
			this.MouseMove += SnippingForm_MouseMove;
			this.MouseUp += SnippingForm_MouseUp;
			this.KeyDown += SnippingForm_KeyDown;
		}

		protected override void OnPaint (PaintEventArgs e)
		{
			if (this.IsDisposed || _fullScreenImage == null) return;
			base.OnPaint (e);

			// 绘制底图
			e.Graphics.DrawImage (_fullScreenImage, 0, 0);

			// 绘制遮罩
			using (Brush shadowBrush = new SolidBrush (Color.FromArgb (120, 0, 0, 0)))
			{
				e.Graphics.FillRectangle (shadowBrush, this.ClientRectangle);
			}

			// 根据不同的模式，绘制不同的高亮区域
			if (_method == SnipMethod.ActiveWindow)
			{
				if (!_currentHoverWindow.IsEmpty)
				{
					// 把当前悬停的窗口亮出来
					e.Graphics.DrawImage (_fullScreenImage, _currentHoverWindow, _currentHoverWindow, GraphicsUnit.Pixel);
					using (Pen borderPen = new Pen (Color.FromArgb (0, 122, 255), 2))
					{
						e.Graphics.DrawRectangle (borderPen, _currentHoverWindow);
					}
				}
			}
			else if (_method == SnipMethod.Lasso)
			{
				if (_lassoPoints.Count > 1)
				{
					using (GraphicsPath path = new GraphicsPath ())
					{
						path.AddLines (_lassoPoints.ToArray ());
						// 将套索内部亮出
						e.Graphics.SetClip (path);
						e.Graphics.DrawImage (_fullScreenImage, 0, 0);
						e.Graphics.ResetClip ();

						// 绘制套索线条
						using (Pen borderPen = new Pen (Color.FromArgb (0, 122, 255), 2))
						{
							e.Graphics.DrawPath (borderPen, path);
						}
					}
				}
			}
			else // Marquee (矩形)
			{
				if (_selectionRect.Width > 0 && _selectionRect.Height > 0)
				{
					e.Graphics.DrawImage (_fullScreenImage, _selectionRect, _selectionRect, GraphicsUnit.Pixel);
					using (Pen borderPen = new Pen (Color.FromArgb (0, 122, 255), 2))
					{
						e.Graphics.DrawRectangle (borderPen, _selectionRect);
					}
				}
			}
		}

		private void SnippingForm_MouseDown (object sender, MouseEventArgs e)
		{
			if (e.Button != MouseButtons.Left) return;

			if (_method == SnipMethod.ActiveWindow)
			{
				// 窗口截图直接确认当前悬停的窗口
				if (!_currentHoverWindow.IsEmpty)
				{
					ExtractBitmap (_currentHoverWindow);
				}
				return;
			}

			_startPoint = e.Location;
			_isDragging = true;

			if (_method == SnipMethod.Lasso)
			{
				_lassoPoints.Clear ();
				_lassoPoints.Add (e.Location);
			}
			else
			{
				_selectionRect = new Rectangle (e.Location, new Size (0, 0));
			}
			this.Invalidate ();
		}

		private void SnippingForm_MouseMove (object sender, MouseEventArgs e)
		{
			if (_method == SnipMethod.ActiveWindow)
			{
				// 找到鼠标所在的最顶层窗口
				Rectangle hoverRect = Rectangle.Empty;
				foreach (var rect in _visibleWindows)
				{
					if (rect.Contains (e.Location))
					{
						hoverRect = rect;
						break;
					}
				}

				if (_currentHoverWindow != hoverRect)
				{
					_currentHoverWindow = hoverRect;
					this.Invalidate ();
				}
				return;
			}

			if (!_isDragging) return;

			if (_method == SnipMethod.Lasso)
			{
				_lassoPoints.Add (e.Location);
			}
			else
			{
				int x = Math.Min (_startPoint.X, e.X);
				int y = Math.Min (_startPoint.Y, e.Y);
				int width = Math.Abs (_startPoint.X - e.X);
				int height = Math.Abs (_startPoint.Y - e.Y);
				_selectionRect = new Rectangle (x, y, width, height);
			}
			this.Invalidate ();
		}

		private void SnippingForm_MouseUp (object sender, MouseEventArgs e)
		{
			if (_method == SnipMethod.ActiveWindow) return;
			if (e.Button != MouseButtons.Left || !_isDragging) return;
			_isDragging = false;

			if (_method == SnipMethod.Lasso)
			{
				if (_lassoPoints.Count > 3)
				{
					using (GraphicsPath path = new GraphicsPath ())
					{
						path.AddLines (_lassoPoints.ToArray ());
						Rectangle bounds = Rectangle.Round (path.GetBounds ());

						Bitmap cropped = new Bitmap (bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
						using (Graphics g = Graphics.FromImage (cropped))
						{
							g.SetClip (new Rectangle (0, 0, bounds.Width, bounds.Height));
							using (GraphicsPath offsetPath = new GraphicsPath ())
							{
								// 将路径相对偏移到 0,0 点
								Point [] pts = new Point [_lassoPoints.Count];
								for (int i = 0; i < _lassoPoints.Count; i++)
								{
									pts [i] = new Point (_lassoPoints [i].X - bounds.X, _lassoPoints [i].Y - bounds.Y);
								}
								offsetPath.AddLines (pts);
								g.SetClip (offsetPath);
								g.DrawImage (_fullScreenImage, 0, 0, bounds, GraphicsUnit.Pixel);
							}
						}
						CroppedImage = cropped;
					}
				}
			}
			else // Marquee
			{
				if (_selectionRect.Width > 5 && _selectionRect.Height > 5)
				{
					ExtractBitmap (_selectionRect);
					return;
				}
			}

			if (CroppedImage != null)
			{
				this.DialogResult = DialogResult.OK;
			}
			else
			{
				this.DialogResult = DialogResult.Cancel;
			}
			this.Close ();
		}

		private void ExtractBitmap (Rectangle rect)
		{
			try
			{
				CroppedImage = _fullScreenImage.Clone (rect, _fullScreenImage.PixelFormat);
				this.DialogResult = DialogResult.OK;
			}
			catch
			{
				this.DialogResult = DialogResult.Cancel;
			}
			this.Close ();
		}

		private void SnippingForm_KeyDown (object sender, KeyEventArgs e)
		{
			if (e.KeyCode == Keys.Escape)
			{
				this.DialogResult = DialogResult.Cancel;
				this.Close ();
			}
		}

		protected override void Dispose (bool disposing)
		{
			if (disposing)
			{
				// 安全释放
				if (_fullScreenImage != null)
				{
					_fullScreenImage.Dispose ();
					_fullScreenImage = null;
				}
			}
			base.Dispose (disposing);
		}
	}
}