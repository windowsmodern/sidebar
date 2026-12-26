using System;
using System.Windows;
using System.Windows.Controls;
namespace WindowsModern.Basket
{
	/// <summary>
	/// 完美还原 Longhorn 4074 原版多选缩略图层叠（圆弧景深）效果的面板。
	/// </summary>
	public class MultiSelectPanel: Panel
	{
		/// <summary>
		/// 测量逻辑。
		/// </summary>
		protected override Size MeasureOverride (Size availableSize)
		{
			foreach (UIElement child in InternalChildren)
			{
				child.Measure (availableSize);
			}
			return availableSize;
		}
		/// <summary>
		/// 核心排列逻辑，严格还原反编译源码中的数学公式。
		/// </summary>
		protected override Size ArrangeOverride (Size finalSize)
		{
			int childCount = InternalChildren.Count;
			if (childCount == 0)
			{
				return finalSize;
			}
			float maxDepthIndex = childCount - 1;
			// 最前层（depthFromFront == 0）的缩放；层数越多，整体略微收缩以为后方层叠留出空间。
			float frontLayerScale = (float)(1.0 - (double)maxDepthIndex / 6.0 * 0.3);
			for (int childIndex = 0; childIndex < childCount; childIndex++)
			{
				UIElement child = InternalChildren [childIndex];
				// 距最前层的深度：0 为最前层，childCount - 1 为最后层。
				int depthFromFront = childCount - 1 - childIndex;
				// 每深入一层缩小 1%。
				float layerScale = (float)((double)frontLayerScale - (double)depthFromFront * 0.01);
				// 沿层叠方向从 0（最后层）到 1（最前层）的归一化进度。
				double normalizedStackProgress = (childCount == 1) ? 0.0 : ((double)(float)(childCount - depthFromFront - 1) / (double)maxDepthIndex);
				float stackProgress = (float)normalizedStackProgress;
				float maxArcY = (float)Math.Sqrt (0.96);
				float minArcY = (float)Math.Sqrt (0.36);
				// 将层叠进度映射到椭圆弧上的水平位置及相应的垂直位置。
				double arcX = 0.6 * (double)stackProgress + 0.2;
				double scaleCompression = 1.0 - (double)frontLayerScale;
				float normalizedArcBottomInset = (float)(((double)(float)Math.Sqrt (Math.Max (0, 1.0 - arcX * arcX)) - (double)minArcY) / ((double)maxArcY - (double)minArcY) * scaleCompression);
				double arrangedWidth = finalSize.Width * layerScale;
				double arrangedHeight = finalSize.Height * layerScale;
				double arrangedX = finalSize.Width * (double)(stackProgress * scaleCompression);
				double arcBottomInset = finalSize.Height * (double)normalizedArcBottomInset;
				double arrangedY = finalSize.Height - arrangedHeight - arcBottomInset;
				double childOpacity = 1.0 - (double)depthFromFront * 0.15;
				child.Opacity = Math.Max (0.1, childOpacity);
				child.Arrange (new Rect (arrangedX, arrangedY, arrangedWidth, arrangedHeight));
				Panel.SetZIndex (child, childCount - depthFromFront);
			}
			return finalSize;
		}
	}
}