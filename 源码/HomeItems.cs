using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    // ListCollectionView can index a read-only IList without asking for every item.
    // Keep each realized item stable for scrolling, selection and recycling.
    sealed class HomeItems<T> : IList, IReadOnlyList<T> where T : class
    {
        readonly T[] items;
        readonly Func<int, T> create;
        internal HomeItems(int count, Func<int, T> create)
        {
            items = new T[count];
            this.create = create;
        }
        public T this[int index] => items[index] ?? (items[index] = create(index));
        public int Count => items.Length;

        internal T Realized(Predicate<T> match) => Array.Find(items, x => x != null && match(x));
        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public int IndexOf(object item) => item is T value ? Array.IndexOf(items, value) : -1;
        public bool Contains(object item) => IndexOf(item) >= 0;
        public void CopyTo(Array array, int index)
        {
            for (int i = 0; i < Count; i++) array.SetValue(this[i], index + i);
        }
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        object IList.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
        int IList.Add(object item) => throw new NotSupportedException();
        void IList.Insert(int index, object item) => throw new NotSupportedException();
        void IList.Clear() => throw new NotSupportedException();
        void IList.Remove(object item) => throw new NotSupportedException();
        void IList.RemoveAt(int index) => throw new NotSupportedException();
    }

    // Bounded per window. Use the actual immutable JPEG array, not a title or work ID,
    // so replacing a cover or restoring a backup cannot display the old image.
    sealed class HomePosters
    {
        const int Limit = 80;
        readonly Dictionary<byte[], ImageSource> decoded = new Dictionary<byte[], ImageSource>();
        readonly Queue<byte[]> order = new Queue<byte[]>();
        Work[] works;
        CancellationToken stop;
        int last = -1;
        byte[][] pending;
        bool working;

        internal void Bind(Work[] source,CancellationToken token)
        {
            works = source;
            stop = token;
            last = -1;
            lock (decoded) pending = null;
        }

        // Only local bytes already in memory. One bounded, replaceable batch per window;
        // jumping far ahead must not queue hundreds of irrelevant covers or fetch URLs.
        internal void LookAhead(int first)
        {
            if (first<0 || first>=works.Length || stop.IsCancellationRequested ||
                last>=0 && Math.Abs(last-first)<8) return;
            int direction = last<0 || first>=last ? 1 : -1;
            last = first;
            var bytes = new List<byte[]>(20);
            for (int n=1;n<=20;n++)
            {
                int index = first+direction*n;
                if (index<0 || index>=works.Length) break;
                var image = works[index].External?.Thumbnail;
                if (image!=null) bytes.Add(image);
            }
            lock (decoded)
            {
                pending = bytes.Count>0 ? bytes.ToArray() : null;
                if (working || pending==null) return;
                working = true;
            }
            var token = stop;
            _ = Task.Run(()=>DecodeAhead(token));
        }

        void DecodeAhead(CancellationToken token)
        {
            while (true)
            {
                byte[][] batch;
                lock (decoded)
                {
                    if (token.IsCancellationRequested || pending==null) { working=false; return; }
                    batch = pending;
                    pending = null;
                }
                foreach (var bytes in batch)
                {
                    lock (decoded) if (pending!=null || token.IsCancellationRequested) break;
                    Get(bytes);
                }
            }
        }

        internal ImageSource Get(byte[] bytes)
        {
            if (bytes == null) return null;
            lock (decoded) if (decoded.TryGetValue(bytes,out var cached)) return cached;
            // Never wait for an image worker while holding the cache lock.
            var image = Pictures.Safe(bytes,220);
            lock (decoded)
            {
                if (decoded.TryGetValue(bytes,out var ready)) return ready;
                if (order.Count == Limit) decoded.Remove(order.Dequeue());
                order.Enqueue(bytes);
                return decoded[bytes] = image;
            }
        }
    }
}
