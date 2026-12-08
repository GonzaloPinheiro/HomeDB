using HomeDB.Application.Services;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Interfaces.Repositories;

namespace HomeDB.Tests.Unit.Application
{
    //Tests unitarios de UserModulePermissionsService.HasAccessAsync. El switch del servicio termina en "_ => false", así que
    //un módulo nuevo que se olvide en él no da error: simplemente nadie (salvo Admin) podría acceder. Estos tests lo detectan.
    public sealed class UserModulePermissionsServiceTests
    {
        private const int UserId = 1;

        //Variables y objetos
        private readonly FakePermissionsRepository _permissionsRepository = new FakePermissionsRepository();

        [Fact]
        public async Task HasAccessAsync_ForEveryModule_ReturnsTrueOnlyWhenItsOwnFlagIsEnabled()
        {
            UserModulePermissionsService service = CreateService();

            foreach (AppModules module in Enum.GetValues<AppModules>())
            {
                //Cada módulo tiene su propiedad "<Módulo>Enabled" en la entidad: si falta, hay que añadirla
                string propertyName = $"{module}Enabled";
                System.Reflection.PropertyInfo? property = typeof(UserModulePermissions).GetProperty(propertyName);
                Assert.True(property != null, $"UserModulePermissions no tiene la propiedad {propertyName}.");

                //Solo el flag de este módulo activado
                UserModulePermissions permissions = new UserModulePermissions { UserId = UserId };
                property!.SetValue(permissions, true);
                _permissionsRepository.Permissions = permissions;

                foreach (AppModules other in Enum.GetValues<AppModules>())
                {
                    bool hasAccess = await service.HasAccessAsync(UserId, other, CancellationToken.None);
                    Assert.Equal(other == module, hasAccess);
                }
            }
        }

        [Fact]
        public async Task HasAccessAsync_ForNewUserDefaults_DeniesTorrents()
        {
            _permissionsRepository.Permissions = new UserModulePermissions { UserId = UserId };

            bool hasAccess = await CreateService().HasAccessAsync(UserId, AppModules.Torrents, CancellationToken.None);

            Assert.False(hasAccess);
        }

        [Fact]
        public async Task HasAccessAsync_WithoutRegisteredPermissions_DeniesAccess()
        {
            _permissionsRepository.Permissions = null;

            bool hasAccess = await CreateService().HasAccessAsync(UserId, AppModules.Torrents, CancellationToken.None);

            Assert.False(hasAccess);
        }

        //Helpers
        //HasAccessAsync solo usa el repositorio de permisos: el repositorio de usuarios y el usuario actual no se tocan.
        private UserModulePermissionsService CreateService()
        {
            return new UserModulePermissionsService(_permissionsRepository, null!, null!);
        }

        //Doble del repositorio de permisos: devuelve los permisos configurados
        private sealed class FakePermissionsRepository : IUserModulePermissionsRepository
        {
            public UserModulePermissions? Permissions { get; set; }

            public Task<UserModulePermissions?> GetByUserIdAsync(int userId, CancellationToken cToken, bool asNoTracking = true)
            {
                return Task.FromResult(Permissions);
            }

            public Task AddAsync(UserModulePermissions permissions, CancellationToken cToken)
            {
                throw new NotSupportedException();
            }

            public Task SaveChangesAsync(CancellationToken cToken)
            {
                throw new NotSupportedException();
            }
        }
    }
}
