using System.Net;
using N3.Client.Lan;
using N3.Client.Lobby;
using N3.Shared.Config;
using NUnit.Framework;

namespace N3.Client.Tests
{
    /// <summary>LAN 방 상태가 로비·방 화면이 쓰는 형식으로 맞게 바뀌는지 확인합니다.</summary>
    public sealed class LanRoomsTests
    {
        static LanRoom Room(string guest, bool ready = false) => new LanRoom { No = 7, Title = "방", Host = "alpha", Guest = guest, GuestReady = ready };

        [Test]
        public void HostCanStartOnlyWhenGuestIsReady()
        {
            Assert.IsFalse(Room("").CanStart);
            Assert.IsFalse(Room("bravo").CanStart);
            Assert.IsTrue(Room("bravo", true).CanStart);
            var started = Room("bravo", true);
            started.Started = true;
            Assert.IsFalse(started.CanStart);
        }

        [Test]
        public void BothSidesSeeThemselvesAndTheOther()
        {
            var host = RoomSnapshot.From(LanRooms.ToRoom(Room("bravo", true), "alpha", "lan", true), "alpha");
            Assert.IsTrue(host.IsLocalHost);
            Assert.AreEqual("bravo", host.Mate.PlayerId);
            Assert.IsTrue(host.CanStart);
            var guest = RoomSnapshot.From(LanRooms.ToRoom(Room("bravo", true), "bravo", "lan"), "bravo");
            Assert.IsFalse(guest.IsLocalHost);
            Assert.IsTrue(guest.IsLocalReady);
            Assert.AreEqual("alpha", guest.Host.PlayerId);
        }

        [Test]
        public void SameIdOnBothPcsStillTellsHostAndGuestApart()
        {
            var host = RoomSnapshot.From(LanRooms.ToRoom(Room("alpha"), "alpha", "lan", true), "alpha");
            Assert.IsTrue(host.IsLocalHost);
            Assert.IsTrue(host.HasMate);
            var guest = RoomSnapshot.From(LanRooms.ToRoom(Room("alpha"), "alpha", "lan"), "alpha");
            Assert.IsFalse(guest.IsLocalHost);
            Assert.IsTrue(guest.HasMate);
        }

        [Test]
        public void ServerRoomsByDefault_LanOnlyWhenChosen()
        {
            var none = new[] { "GRAFTWAKE.exe" };
            Assert.IsFalse(LanRooms.Chosen(NetworkProfiles.Local, none, false), "local 기본은 메인 서버 방 → 전투 서버");
            Assert.IsFalse(LanRooms.Chosen(NetworkProfiles.Team, none, false), "team 기본은 메인 서버 방 → 전투 서버");
            Assert.IsTrue(LanRooms.Chosen(NetworkProfiles.Local, new[] { "GRAFTWAKE.exe", "-lan", "host" }, false));
            Assert.IsTrue(LanRooms.Chosen(NetworkProfiles.Team, new[] { "GRAFTWAKE.exe", "-lan", "192.168.1.53" }, false));
            Assert.IsTrue(LanRooms.Chosen(NetworkProfiles.Local, new[] { "GRAFTWAKE.exe", "-lan", "lobby" }, false));
            Assert.IsTrue(LanRooms.Chosen(NetworkProfiles.Local, none, true), "에디터 메뉴로 고름");
            Assert.IsFalse(LanRooms.Chosen(NetworkProfiles.Cloud, new[] { "GRAFTWAKE.exe", "-lan", "host" }, true), "cloud 는 항상 서버");
        }

        [Test]
        public void BroadcastAddressFollowsSubnetMask()
        {
            Assert.AreEqual("192.168.1.255", LanDiscovery.Broadcast(IPAddress.Parse("192.168.1.53"), IPAddress.Parse("255.255.255.0")).ToString());
            Assert.AreEqual("172.20.159.255", LanDiscovery.Broadcast(IPAddress.Parse("172.20.144.1"), IPAddress.Parse("255.255.240.0")).ToString());
        }
    }
}
