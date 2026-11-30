using BlubLib.DotNetty.Handlers.MessageHandling;
using Netsphere.Network.Message.P2P;
using NLog;
using NLog.Fluent;
using ProudNet.Handlers;

namespace Netsphere.Network.Services
{
    internal class PeerService : ProudMessageHandler
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        [MessageHandler(typeof(PlayerSpawnReqMessage))]
        public void PlayerSpawnReq(RelaySession session, PlayerSpawnReqMessage message)
        {
            var plr = session.Player;
            var roomInfo = plr.RoomInfo;

            Logger.Info()
                .Account(plr)
                .Message("PlayerSpawnReq: Peer={0} Team={1} Costumes={2} Weapons={3}",
                    message.Character.Id.PeerId, message.Character.Team,
                    message.Character.Costumes.Length, message.Character.Weapons.Length)
                .Write();

            if (roomInfo.PeerId != 0)
                return;

            roomInfo.PeerId = new LongPeerId(plr.Account.Id, message.Character.Id.PeerId);
        }

        [MessageHandler(typeof(PlayerSpawnAckMessage))]
        public void PlayerSpawnAck(RelaySession session, PlayerSpawnAckMessage message)
        {
            Logger.Info()
                .Account(session.Player)
                .Message("PlayerSpawnAck: Peer={0} Team={1} Costumes={2} Weapons={3}",
                    message.Character.Id.PeerId, message.Character.Team,
                    message.Character.Costumes.Length, message.Character.Weapons.Length)
                .Write();
        }

        [MessageHandler(typeof(StateSyncMessage))]
        public void StateSync(RelaySession session, StateSyncMessage message)
        {
            var plr = session.Player;

            if (plr.RoomInfo.Mode == PlayerGameMode.Normal && plr.RoomInfo.State != PlayerState.Lobby)
            {
                switch (message.State)
                {
                    case ActorState.Death:
                        plr.RoomInfo.State = PlayerState.Dead;
                        break;

                    case ActorState.Ghost:
                        if (plr.RoomInfo.State == PlayerState.Dead)
                            plr.RoomInfo.State = PlayerState.Dead;
                        break;

                    case ActorState.Respawn:
                        plr.RoomInfo.State = PlayerState.Alive;
                        break;
                }
            }
        }
    }
}
