#pragma warning disable CS8618

using System;
using System.Collections.Generic;
using System.Threading;

namespace MessagePipe.Internal
{
    internal sealed class FreeList<T> : IDisposable
        where T : class
    {
        internal struct Entry
        {
            public T? Value;
            public long Version; // version of the list when the value was added
        }

        const int InitialCapacity = 4;
        const int MinShrinkStart = 8;

        Entry[] entries;
        long version;
        int count;
        FastQueue<int> freeIndex;
        bool isDisposed;
        readonly object gate = new object();

        public FreeList()
        {
            Initialize();
        }

        /// <summary>
        /// No lock, safe for iterate. Iterator must skip the entry that Version is newer than <paramref name="version"/>,
        /// it was added after the iteration started(for example, handler subscribes again while publishing).
        /// </summary>
        public Entry[] GetEntries(out long version)
        {
            version = Volatile.Read(ref this.version); // must read before entries.
            return Volatile.Read(ref entries);
        }

        public int GetCount()
        {
            lock (gate)
            {
                return count;
            }
        }

        public int Add(T value)
        {
            lock (gate)
            {
                if (isDisposed) throw new ObjectDisposedException(nameof(FreeList<T>));

                if (freeIndex.Count != 0)
                {
                    var index = freeIndex.Dequeue();
                    SetEntry(entries, index, value);
                    count++;
                    return index;
                }
                else
                {
                    // resize
                    var newEntries = new Entry[entries.Length * 2];
                    Array.Copy(entries, 0, newEntries, 0, entries.Length);
                    freeIndex.EnsureNewCapacity(newEntries.Length);
                    for (int i = entries.Length; i < newEntries.Length; i++)
                    {
                        freeIndex.Enqueue(i);
                    }

                    var index = freeIndex.Dequeue();
                    SetEntry(newEntries, index, value);
                    count++;
                    Volatile.Write(ref entries, newEntries);
                    return index;
                }
            }
        }

        void SetEntry(Entry[] array, int index, T value)
        {
            // entry becomes visible to the iterator by Value so set Version before it.
            var newVersion = version + 1;
            array[index].Version = newVersion;
            Volatile.Write(ref array[index].Value, value);
            Volatile.Write(ref version, newVersion);
        }

        public void Remove(int index, bool shrinkWhenEmpty)
        {
            lock (gate)
            {
                if (isDisposed) return; // do nothing

                ref var v = ref entries[index].Value;
                if (v == null) throw new KeyNotFoundException($"key index {index} is not found.");

                v = null;
                freeIndex.Enqueue(index);
                count--;

                if (shrinkWhenEmpty && count == 0 && entries.Length > MinShrinkStart)
                {
                    Initialize(); // re-init.
                }
            }
        }

        /// <summary>
        /// Dispose and get cleared count.
        /// </summary>
        public bool TryDispose(out int clearedCount)
        {
            lock (gate)
            {
                if (isDisposed)
                {
                    clearedCount = 0;
                    return false;
                }

                clearedCount = count;
                Dispose();
                return true;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (isDisposed) return;
                isDisposed = true;

                freeIndex = null!;
                entries = Array.Empty<Entry>();
                count = 0;
            }
        }

        // [MemberNotNull(nameof(freeIndex), nameof(entries))]
        void Initialize()
        {
            freeIndex = new FastQueue<int>(InitialCapacity);
            for (int i = 0; i < InitialCapacity; i++)
            {
                freeIndex.Enqueue(i);
            }
            count = 0;

            Volatile.Write(ref entries, new Entry[InitialCapacity]);
        }
    }
}