using System;
using System.Windows;
using System.Windows.Controls;
namespace WindowsModern.Basket
{
	/// <summary>
	/// 方形取景面板。
	/// 自身永远是正方形（边长 = min(宽, 高)），子元素槽位被夹在正方形内且不超过自身
	/// DesiredSize，子元素在正方形区域内按其 HorizontalAlignment / VerticalAlignment 定位。
	/// </summary>
	public class SquarePanel: Panel
	{
		protected override Size MeasureOverride (Size availableSize)
		{
			// 1. 先测量所有子元素（拿到 DesiredSize），约束仍用原始 availableSize
			UIElementCollection children = InternalChildren;
			for (int i = 0; i < children.Count; i++)
			{
				children [i].Measure (availableSize);
			}

			// 2. 自身汇报正方形：边长 = min(可用宽, 可用高)
			double side = Math.Min (availableSize.Width, availableSize.Height);

			// 3. 无限约束兜底：WPF 不允许 MeasureOverride 返回 Infinity。
			//    只有宽高同时为 Infinity 时 side 才会是 Infinity；
			//    此时退化为所有子元素 DesiredSize 的最大边长。
			if (double.IsInfinity (side))
			{
				double maxW = 0.0, maxH = 0.0;
				for (int i = 0; i < children.Count; i++)
				{
					Size d = children [i].DesiredSize;
					if (d.Width > maxW) maxW = d.Width;
					if (d.Height > maxH) maxH = d.Height;
				}
				side = Math.Max (maxW, maxH);
			}

			return new Size (side, side);
		}

		protected override Size ArrangeOverride (Size finalSize)
		{
			// 方形参考区域
			double side = Math.Min (finalSize.Width, finalSize.Height);
			var reference = new Rect (0, 0, side, side);

			UIElementCollection children = InternalChildren;
			for (int i = 0; i < children.Count; i++)
			{
				UIElement child = children [i];

				// 槽位尺寸：不超过方形，也不超过自身 DesiredSize
				// （DesiredSize 已含子元素 Margin，与 Longhorn 语义一致）
				double w = Math.Min (side, child.DesiredSize.Width);
				double h = Math.Min (side, child.DesiredSize.Height);

				// 在参考正方形内按对齐方式定位
				double x = AlignHorizontally (
					(child as FrameworkElement)?.HorizontalAlignment ?? HorizontalAlignment.Left,
					reference.Width, w);
				double y = AlignVertically (
					(child as FrameworkElement)?.VerticalAlignment ?? VerticalAlignment.Top,
					reference.Height, h);

				child.Arrange (new Rect (x, y, w, h));
			}

			// 现代 WPF 必须返回 finalSize
			return finalSize;
		}

		private static double AlignHorizontally (HorizontalAlignment align, double container, double child)
		{
			switch (align)
			{
				case HorizontalAlignment.Center: return (container - child) / 2.0;
				case HorizontalAlignment.Right: return container - child;
				default: return 0.0; // Left / Stretch → 贴左
			}
		}

		private static double AlignVertically (VerticalAlignment align, double container, double child)
		{
			switch (align)
			{
				case VerticalAlignment.Center: return (container - child) / 2.0;
				case VerticalAlignment.Bottom: return container - child;
				default: return 0.0; // Top / Stretch → 贴顶
			}
		}
	}
}
