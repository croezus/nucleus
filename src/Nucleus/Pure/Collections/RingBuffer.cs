using System;

namespace Nucleus.Pure.Collections
{
    /// <summary>Fixed-capacity ring buffer. When full, adding overwrites the oldest item. Not thread-safe.</summary>
    public sealed class RingBuffer<T>
    {
        private T[] _items;
        private int _start;
        private int _count;

        public RingBuffer(int capacity)
        {
            _items = new T[Math.Max(1, capacity)];
        }

        public int Count => _count;

        public int Capacity => _items.Length;

        /// <summary>Item <paramref name="index"/>, where 0 is the oldest.</summary>
        public ref readonly T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
                return ref _items[(_start + index) % _items.Length];
            }
        }

        /// <summary>Replaces item at logical <paramref name="index"/> (0 = oldest) in place.</summary>
        public void Set(int index, in T item)
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            _items[(_start + index) % _items.Length] = item;
        }

        public void Add(in T item)
        {
            int slot = (_start + _count) % _items.Length;
            _items[slot] = item;
            if (_count < _items.Length)
            {
                _count++;
            }
            else
            {
                _start = (_start + 1) % _items.Length;
            }
        }

        public void Clear()
        {
            Array.Clear(_items, 0, _items.Length);
            _start = 0;
            _count = 0;
        }

        /// <summary>Changes the capacity and keeps the newest items that fit.</summary>
        public void Resize(int capacity)
        {
            capacity = Math.Max(1, capacity);
            if (capacity == _items.Length)
            {
                return;
            }
            var next = new T[capacity];
            int keep = Math.Min(_count, capacity);
            for (int i = 0; i < keep; i++)
            {
                next[i] = this[_count - keep + i];
            }
            _items = next;
            _start = 0;
            _count = keep;
        }
    }
}
