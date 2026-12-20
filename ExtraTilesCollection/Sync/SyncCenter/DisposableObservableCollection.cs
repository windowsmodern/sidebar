using System;
using System.Collections.ObjectModel;

namespace WindowsModern.Sync
{
    /// <summary>
    /// 支持释放的可观察集合。释放时会释放其中的元素并清空集合。
    /// </summary>
    public class DisposableObservableCollection<T> : ObservableCollection<T>, IDisposable
    {
        private bool _disposed;

        public DisposableObservableCollection()
        {
        }

        public bool IsDisposed
        {
            get { return _disposed; }
        }

        protected override void InsertItem(int index, T item)
        {
            ThrowIfDisposed();
            base.InsertItem(index, item);
        }

        protected override void SetItem(int index, T item)
        {
            ThrowIfDisposed();
            base.SetItem(index, item);
        }

        protected override void RemoveItem(int index)
        {
            ThrowIfDisposed();
            base.RemoveItem(index);
        }

        protected override void ClearItems()
        {
            ThrowIfDisposed();
            base.ClearItems();
        }

        protected override void MoveItem(int oldIndex, int newIndex)
        {
            ThrowIfDisposed();
            base.MoveItem(oldIndex, newIndex);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = Count - 1; i >= 0; i--)
            {
                IDisposable disposable = this[i] as IDisposable;
                if (disposable != null)
                {
                    try { disposable.Dispose(); }
                    catch { }
                }
            }

            try { base.ClearItems(); }
            catch { }
        }
    }
}
