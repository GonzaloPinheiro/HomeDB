using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Infrastructure.Data;
using HomeDB.Infrastructure.Repositories;
using HomeDB.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace HomeDB.Tests.Integration
{
    //Comprueba contra PostgreSQL real la consulta que usa la reconciliación con qBittorrent (fases guardadas como texto y
    //filtro por lista de infohashes), que con una base de datos en memoria no se probaría igual.
    public sealed class TorrentReconciliationRepositoryTests : IntegrationTestBase
    {
        public TorrentReconciliationRepositoryTests(HomeDbApiFactory factory) : base(factory)
        {
        }

        [Fact]
        public async Task GetForReconciliationAsync_ReturnsActivePhasesAndTheTorrentsPresentInTheEngine()
        {
            int ownerId = await Factory.CreateUserAsync("test.reconcile.repo", "Password123!", RolesList.Admin);

            using IServiceScope scope = Factory.Services.CreateScope();
            AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            dbContext.Torrents.AddRange(
                NewTorrent('1', TorrentPhase.Queued, ownerId),
                NewTorrent('2', TorrentPhase.Downloading, ownerId),
                NewTorrent('3', TorrentPhase.Cancelled, ownerId),
                NewTorrent('4', TorrentPhase.Downloaded, ownerId),   //Solo si el motor lo tiene
                NewTorrent('5', TorrentPhase.Failed, ownerId),       //Solo si el motor lo tiene
                NewTorrent('6', TorrentPhase.Downloaded, ownerId));  //El motor no lo tiene: no interesa
            await dbContext.SaveChangesAsync();

            TorrentRepository repository = new TorrentRepository(dbContext);
            List<Torrent> result = await repository.GetForReconciliationAsync(new[] { new string('4', 40), new string('5', 40) }, CancellationToken.None);

            Assert.Equal(new[] { '1', '2', '3', '4', '5' }, result.Select(t => t.InfoHash[0]).OrderBy(c => c).ToArray());
        }

        [Fact]
        public async Task GetForReconciliationAsync_WithNoEngineTorrents_ReturnsOnlyActivePhases()
        {
            int ownerId = await Factory.CreateUserAsync("test.reconcile.repo.empty", "Password123!", RolesList.Admin);

            using IServiceScope scope = Factory.Services.CreateScope();
            AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            dbContext.Torrents.AddRange(
                NewTorrent('1', TorrentPhase.Queued, ownerId),
                NewTorrent('4', TorrentPhase.Downloaded, ownerId));
            await dbContext.SaveChangesAsync();

            TorrentRepository repository = new TorrentRepository(dbContext);
            List<Torrent> result = await repository.GetForReconciliationAsync(Array.Empty<string>(), CancellationToken.None);

            Torrent single = Assert.Single(result);
            Assert.Equal(TorrentPhase.Queued, single.Phase);
        }

        [Fact]
        public async Task GetByPhaseAsync_ReturnsOnlyThatPhaseOldestFirst_AndMovingIsStoredWithoutAMigration()
        {
            int ownerId = await Factory.CreateUserAsync("test.reconcile.repo.phase", "Password123!", RolesList.Admin);

            using IServiceScope scope = Factory.Services.CreateScope();
            AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            DateTime now = DateTime.UtcNow;
            Torrent newest = NewTorrent('1', TorrentPhase.Moving, ownerId);
            newest.UpdatedAt = now;
            Torrent oldest = NewTorrent('2', TorrentPhase.Moving, ownerId);
            oldest.UpdatedAt = now.AddMinutes(-10);
            dbContext.Torrents.AddRange(newest, oldest, NewTorrent('3', TorrentPhase.Downloaded, ownerId), NewTorrent('4', TorrentPhase.Downloading, ownerId));
            await dbContext.SaveChangesAsync();

            //Contexto nuevo: lo leído viene de la base de datos, no de lo que ya tenía en memoria el contexto que lo guardó
            using IServiceScope readScope = Factory.Services.CreateScope();
            TorrentRepository repository = new TorrentRepository(readScope.ServiceProvider.GetRequiredService<AppDbContext>());
            List<Torrent> result = await repository.GetByPhaseAsync(TorrentPhase.Moving, CancellationToken.None);

            Assert.Equal(new[] { '2', '1' }, result.Select(t => t.InfoHash[0]).ToArray());
            Assert.All(result, t => Assert.Equal(TorrentPhase.Moving, t.Phase));
        }

        private static Torrent NewTorrent(char hashChar, TorrentPhase phase, int ownerId)
        {
            return new Torrent
            {
                InfoHash = new string(hashChar, 40),
                Name = $"torrent {hashChar}",
                Type = TorrentType.Media,
                DestinationLocationKey = "media",
                Phase = phase,
                Magnet = $"magnet:?xt=urn:btih:{new string(hashChar, 40)}",
                OwnerId = ownerId
            };
        }
    }
}
