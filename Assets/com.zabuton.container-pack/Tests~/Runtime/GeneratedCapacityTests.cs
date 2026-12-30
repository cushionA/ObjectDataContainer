using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using ODC.Attributes;
using Unity.Collections;

namespace ODC.Tests
{
    public struct SmallRow { public byte Value; }

    [StructLayout(LayoutKind.Sequential, Size = 128)]
    public struct LargeRow { public int Value; }

    public sealed class RowOwner { }

    [InitialCapacity(16384)]
    [ContainerSetting(structType: new[] { typeof(SmallRow) }, GenerateGameObjectAccessors = false)]
    public partial class SmallRows { public partial void Dispose(); }

    [ContainerSetting(structType: new[] { typeof(LargeRow) }, classType: new[] { typeof(RowOwner) })]
    public partial class LargeRows { public partial void Dispose(); }

    [ContainerSetting(classType: new[] { typeof(RowOwner) })]
    public partial class Owners { public partial void Dispose(); }

    public sealed class GeneratedCapacityTests
    {
        [Test]
        public void Allocation_DependsOnColumnLayoutAndIncludesAlignmentAndIndexes()
        {
            // 3 slots, 5 prime buckets, 3 entries (3 ints each) padded to 64 bytes.
            const int indexes = 64 + (5 + 3 + 3) * sizeof(int);
            long limit = SmallRows.GetRequiredBytes(3);
            Assert.AreEqual(indexes + 64, limit);
            Assert.AreEqual(indexes + 3 * IntPtr.Size, Owners.GetRequiredBytes(3));
            Assert.AreEqual(indexes + 3 * (128 + IntPtr.Size), LargeRows.GetRequiredBytes(3));
            using SmallRows small = new SmallRows(3, Allocator.Persistent, limit);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                using LargeRows large = new LargeRows(3, Allocator.Persistent, limit);
            });
        }

        [Test]
        public void SmallRows_FillBeyondOldBucketTableAndUpdateAtCapacity()
        {
            const int capacity = 16384;
            InitialCapacityAttribute setting = (InitialCapacityAttribute)Attribute.GetCustomAttribute(
                typeof(SmallRows), typeof(InitialCapacityAttribute));
            Assert.AreEqual(capacity, setting.Capacity);
            using SmallRows rows = new SmallRows();
            Assert.AreEqual(capacity, rows.MaxCapacity);
            for (int i = 0; i < capacity; i++)
            {
                rows.AddByHash(i, new SmallRow { Value = (byte)(i % 256) });
            }
            Assert.Throws<InvalidOperationException>(() => rows.AddByHash(capacity, default));
            rows.AddByHash(capacity - 1, new SmallRow { Value = 7 });
            Assert.IsTrue(rows.RemoveByHash(5));
            Assert.IsTrue(rows.TryGetSmallRowByHash(capacity - 1, out SmallRow moved));
            Assert.AreEqual(7, moved.Value);
            rows.AddByHash(capacity, default);
            Assert.AreEqual(capacity, rows.Count);
        }

        [Test]
        public void GameObjectAccessors_RespectExplicitOptOutAndKeepHashLookups()
        {
            Assert.IsNull(typeof(SmallRows).GetMethod("Add"));
            Assert.IsNull(typeof(SmallRows).GetMethod("TryGetSmallRowByGameObject"));
            Assert.IsNull(typeof(SmallRows).GetMethod("TryGetValue"));
            Assert.IsNull(typeof(SmallRows).GetMethod("ContainsKey"));
            Assert.IsNull(typeof(SmallRows).GetMethod("Remove"));
            Assert.IsNotNull(typeof(LargeRows).GetMethod("TryGetRowOwnerByGameObject"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new InitialCapacityAttribute(0));
            using LargeRows rows = new LargeRows(2);
            Assert.IsFalse(rows.ContainsKey(null));
            Assert.IsFalse(rows.TryGetValue(null, out _, out _, out int index));
            Assert.AreEqual(-1, index);
        }

        [Test]
        public void Dispose_InvalidatesNativeViewsAndRejectsHashAccess()
        {
            using LargeRows rows = new LargeRows(2);
            rows.AddByHash(7, new LargeRow { Value = 42 }, new RowOwner());
            Assert.IsTrue(rows.ContainsKeyByHash(7));
            rows.Dispose();
            rows.Dispose();

            Assert.AreEqual(0, rows.Count);
            Assert.AreEqual(0, rows.GetLargeRowReadOnly().Length);
            Assert.IsFalse(rows.TryGetLargeRowByIndex(0, out _));
            Assert.IsFalse(rows.TryGetRowOwnerByIndex(0, out _));
            Assert.Throws<ObjectDisposedException>(() => rows.ContainsKeyByHash(7));
            Assert.Throws<ObjectDisposedException>(() => rows.AddByHash(8, default, null));
            Assert.Throws<ObjectDisposedException>(() => rows.RemoveByHash(7));
        }

        [Test]
        public void Entries_ReuseCollisionsAtCapacityAcrossClearAndSwapBack()
        {
            using Owners owners = new Owners(3);
            RowOwner survivor = new RowOwner();
            owners.AddByHash(1, new RowOwner());
            owners.AddByHash(6, new RowOwner());
            owners.AddByHash(11, survivor);
            for (int i = 0; i < 32; i++)
            {
                Assert.IsTrue(owners.RemoveByHash(6));
                owners.AddByHash(6, new RowOwner());
                Assert.IsTrue(owners.TryGetIndexByHash(11, out int index));
                Assert.AreSame(survivor, owners.GetRowOwnerByIndex(index));
            }
            owners.Clear();
            Assert.IsFalse(owners.ContainsKeyByHash(11));
            for (int i = 0; i < 3; i++) { owners.AddByHash(i, survivor); }
            Assert.AreEqual(3, owners.Count);
        }
    }
}
