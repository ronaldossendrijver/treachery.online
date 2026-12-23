/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Treachery.Test;

[TestClass]
public class SkinSerializationTests
{
    [TestMethod]
    public void SaveAndLoadSkin()
    {
        var leader = LeaderManager.LeaderLookup.Find(1008);
        var oldName = DefaultSkin.Default.Describe(leader);
        var skinData = Utilities.Serialize(DefaultSkin.Default);
        File.WriteAllText("skin.json", skinData);

        var skinToTest = Utilities.Deserialize<Skin>(File.ReadAllText("skin.json"));
        if (skinToTest is null) throw new Exception("Skin could not be deserialized");
        Assert.AreEqual(oldName, skinToTest.Describe(leader));
    }

    [TestMethod]
    public void LoadInvalidSkinReportsValidationError()
    {
        var exception = Assert.ThrowsExactly<InvalidDataException>(() => Skin.Load("P", DefaultSkin.Default));

        Assert.AreEqual("This is not a valid skin file", exception.Message);
    }

    [TestMethod]
    public void LoadSkinFillsMissingCardArtworkFromDonorWithoutReplacingCustomArtwork()
    {
        const string customCardImage = "/custom/card.png";
        var custom = new Skin { TreacheryCardImage_URL = { [1] = customCardImage } };

        var loaded = Skin.Load(Utilities.Serialize(custom), DefaultSkin.Default);
        var solaris = TreacheryCardManager.Items.First(card => card.Type == TreacheryCardType.Solaris);

        Assert.AreEqual(customCardImage, loaded.GetImageUrl(TreacheryCardManager.Lookup.Find(1)));
        Assert.AreEqual(DefaultSkin.Default.TreacheryCardImage_URL[200], loaded.GetImageUrl(solaris));
    }

    [TestMethod]
    public void EditionUsesBoardLabelsInMessagesWithoutChangingTheSavedSkin()
    {
        var custom = new Skin { TerritoryName_STR = { [21] = "Hole in the Wall" } };
        var loaded = Skin.Load(custom.SkinToString(), DefaultSkin.Default);
        var edition = loaded.ForSecondEdition();
        var map = new Game().Map;
        var hole = map.Locations(false).First(l => l.Territory.SkinId == 21).Territory;
        var message = Message.Express("Move to ", hole);

        Assert.AreEqual("Move to Hole in the Rock", message.ToString(edition));
        Assert.AreEqual("Move to Hole in the Wall", message.ToString(loaded));
        Assert.AreEqual("Kinetic Weapon", edition.Describe(TreacheryCardType.Projectile));
        Assert.AreEqual("Kinetic Defense", edition.Describe(TreacheryCardType.ProjectileDefense));
        Assert.AreEqual("Projectile Weapon", loaded.Describe(TreacheryCardType.Projectile));
        Assert.AreEqual("Projectile Defense", loaded.Describe(TreacheryCardType.ProjectileDefense));
        Assert.AreEqual("Cave of Birds", edition.Describe(map.HabbanyaSietch));
        Assert.AreEqual("Habbanya Sietch", loaded.Describe(map.HabbanyaSietch));
        Assert.AreEqual("./art/secondedition/map.webp", edition.Map_URL);
        Assert.AreEqual("./art/map.svg", loaded.Map_URL);
        Assert.IsFalse(edition.DrawResourceIconsOnMap);
    }

    [TestMethod]
    public void EditionOverridesRoundTripAndKeepCustomMapAndFallbackArt()
    {
        var custom = new Skin
        {
            Map_URL = "/custom/map.svg",
            TerritoryName_STR = { [3] = "Custom Arrakeen" },
            TreacheryCardName_STR = { [21] = "Legacy Atomics" },
            TreacheryCardImage_URL = { [21] = "/custom/atomics.png", [27] = "/custom/weather.png" },
            SecondEditionTreacheryCardImage_URL = { [27] = "/custom/2e-weather.png" },
            SecondEditionTreacheryCardType_STR = { [TreacheryCardType.Projectile] = "Custom Kinetic Weapon" }
        };
        var loaded = Skin.Load(custom.SkinToString(), DefaultSkin.Default);
        var edition = loaded.ForSecondEdition();
        var atomics = TreacheryCardManager.Lookup.Find(21)!;
        var weather = TreacheryCardManager.Lookup.Find(27)!;

        Assert.AreEqual("/custom/map.svg", edition.Map_URL);
        Assert.AreEqual("Custom Arrakeen", edition.Describe(new Game().Map.Arrakeen));
        Assert.AreEqual("Family Atomics", edition.Describe(atomics));
        Assert.AreEqual("Legacy Atomics", loaded.Describe(atomics));
        Assert.AreEqual("Custom Kinetic Weapon", edition.Describe(TreacheryCardType.Projectile));
        Assert.AreEqual("/custom/atomics.png", edition.GetImageUrl(atomics));
        Assert.AreEqual("/custom/2e-weather.png", edition.GetImageUrl(weather));
        Assert.AreEqual("/custom/weather.png", loaded.GetImageUrl(weather));
    }
}
