using Internal;

namespace Global.Lobbies;

public static class LobbiesExtensions
{
    extension(IScopeBuilder builder)
    {
        // The requests of the local user to the meta: the scope registers its IMetaSocket (the meta backend).
        public IScopeBuilder AddMatchmaking()
        {
            builder.Register<Matchmaking>()
                   .As<IMatchmaking>();

            return builder;
        }

        // The scope of a lobby session: the lobby service, fetched from the session before the players (the session
        // callbacks run in the order of the setup).
        public IScopeBuilder AddLobbyNetworkService()
        {
            return builder.AddLobbyNetworkService<LobbyNetworkService>();
        }

        // A lobby service of the game (its own properties, CollectProperties).
        public IScopeBuilder AddLobbyNetworkService<TService>()
            where TService : LobbyNetworkService
        {
            builder.Register<TService>()
                   .AsSelf()
                   .As<IScopeSetup>();

            return builder;
        }
    }
}
