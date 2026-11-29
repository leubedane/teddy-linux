using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TonieFile;
using Xunit;

namespace TeddyBench.Core.Tests
{
    public class TonieLabelsTests
    {
        private const string Uid = "E00403500102AB12";
        private const string OtherUid = "E00403500102CD34";
        private static readonly byte[] Png = { (byte)'P', (byte)'N', (byte)'G' };

        [Fact]
        public void Set_IsPersistedByUid_WithImageNextToTheJson()
        {
            using (var dir = new TempDir())
            {
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"));
                labels.Set(Uid.ToLowerInvariant(), "AABB", " Dino ", "  ", Png);

                var label = new TonieLabels(dir.Combine("tonieLabels.json")).Get(Uid);
                Assert.Equal("AABB", label.Hash);
                Assert.Equal("Dino", label.Name);
                Assert.Null(label.Notes);
                Assert.Equal("customImages/" + Uid + ".png", label.Image);
                Assert.Equal(Png, File.ReadAllBytes(dir.Combine("customImages", Uid + ".png")));
                Assert.Equal(dir.Combine("customImages", Uid + ".png"), labels.GetImagePath(label));

                labels.Set(Uid, "AABB", "Dino", null, clearImage: true);
                Assert.Null(labels.Get(Uid).Image);
                Assert.False(File.Exists(dir.Combine("customImages", Uid + ".png")));
            }
        }

        [Fact]
        public void ContentWritten_KeepsTheLabel_AndRecordsHashAndTime()
        {
            using (var dir = new TempDir())
            {
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"));
                labels.Set(Uid, "OLD", "Dino", "blue", Png);
                var when = new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);

                labels.ContentWritten(Uid, "NEW", when);

                var label = labels.Get(Uid);
                Assert.Equal("NEW", label.Hash);
                Assert.Equal(when, label.LastWritten);
                Assert.Equal("Dino", label.Name);
                Assert.Equal("blue", label.Notes);
                Assert.NotNull(label.Image);

                /* a Tag without a label only remembers the write */
                labels.ContentWritten(OtherUid, "X", when);
                Assert.False(labels.Get(OtherUid).HasContent);
            }
        }

        [Fact]
        public void Move_ReKeysTheLabelAndRenamesItsImage()
        {
            using (var dir = new TempDir())
            {
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"));
                labels.Set(Uid, "AABB", "Dino", null, Png);
                labels.Set(OtherUid, "CCDD", "Replaced", null, new byte[] { 1 });

                labels.Move(Uid, OtherUid);

                Assert.Null(labels.Get(Uid));
                var moved = new TonieLabels(dir.Combine("tonieLabels.json")).Get(OtherUid);
                Assert.Equal("Dino", moved.Name);
                Assert.Equal(Png, File.ReadAllBytes(labels.GetImagePath(moved)));
                Assert.False(File.Exists(dir.Combine("customImages", Uid + ".png")));
            }
        }

        [Fact]
        public void Remove_DeletesLabelAndImage()
        {
            using (var dir = new TempDir())
            {
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"));
                labels.Set(Uid, "AABB", "Dino", null, Png);

                labels.Remove(Uid);

                Assert.Null(labels.Get(Uid));
                Assert.False(File.Exists(dir.Combine("customImages", Uid + ".png")));
                Assert.Null(new TonieLabels(dir.Combine("tonieLabels.json")).Get(Uid));
            }
        }

        [Fact]
        public void GetOrMigrate_TakesTheOldNameOnlyForTagsWithoutLabel()
        {
            using (var dir = new TempDir())
            {
                var legacy = new Dictionary<string, string> { { "AABB", "Old name" } };
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"), h => legacy.TryGetValue(h, out string n) ? n : null);

                Assert.Null(labels.GetOrMigrate(Uid, "CCDD"));
                Assert.Equal("Old name", labels.GetOrMigrate(Uid, "AABB").Name);
                Assert.Equal("AABB", new TonieLabels(dir.Combine("tonieLabels.json")).Get(Uid).Hash);

                labels.Set(OtherUid, "AABB", "Mine", null);
                Assert.Equal("Mine", labels.GetOrMigrate(OtherUid, "AABB").Name);
            }
        }

        [Fact]
        public void FindByHash_ListsOtherLabelledTagsWithThatContent()
        {
            using (var dir = new TempDir())
            {
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"));
                labels.Set(Uid, "AABB", "Dino", null);
                labels.ContentWritten(OtherUid, "AABB");

                Assert.Empty(labels.FindByHash("AABB", Uid));
                Assert.Equal(Uid, labels.FindByHash("AABB", OtherUid).Single().Key);
            }
        }

        [Fact]
        public void UnreadableFile_IsNeverOverwritten()
        {
            using (var dir = new TempDir())
            {
                File.WriteAllText(dir.Combine("tonieLabels.json"), "{ broken");
                var labels = new TonieLabels(dir.Combine("tonieLabels.json"), h => "Old name");

                Assert.Null(labels.GetOrMigrate(Uid, "AABB"));
                Assert.NotNull(labels.LoadError);
                Assert.Throws<IOException>(() => labels.Set(Uid, "AABB", "Dino", null));
                Assert.Equal("{ broken", File.ReadAllText(dir.Combine("tonieLabels.json")));
            }
        }
    }
}
