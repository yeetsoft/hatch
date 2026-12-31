using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Design;

namespace Hatch.Api.Ef;

/// <summary>
/// Changes what <c>dotnet ef</c> writes: a new migration's Designer file holds
/// the product version and no model, and <c>migrations remove</c> refuses. A full
/// copy of the model in every migration was most of the source this project
/// compiled. EF finds this class by itself and reads only the first
/// <see cref="IDesignTimeServices"/> in the assembly, so whatever else has to
/// change at design time is registered here. See <c>docs/migrations.md</c>.
/// </summary>
public class MigrationDesignTimeServices : IDesignTimeServices
{
    public void ConfigureDesignTimeServices(IServiceCollection services) =>
        services
            .AddSingleton<IMigrationsCodeGenerator, ShortDesignerGenerator>()
            .AddScoped<IMigrationsScaffolder, NoRemoveScaffolder>();

    /// <summary>The Designer file only. The model snapshot is written whole, as ever.</summary>
    private sealed class ShortDesignerGenerator(
        MigrationsCodeGeneratorDependencies dependencies,
        CSharpMigrationsGeneratorDependencies csharpDependencies)
        : CSharpMigrationsGenerator(dependencies, csharpDependencies)
    {
        public override string GenerateMetadata(
            string? migrationNamespace, Type contextType, string migrationName, string migrationId, IModel targetModel)
        {
            // The version stays: without it, EF writes an ALTER COLUMN with a TYPE it has no need of.
            var versionOnly = new ModelBuilder();
            versionOnly.HasAnnotation("ProductVersion", targetModel.GetProductVersion());
            return base.GenerateMetadata(
                migrationNamespace, contextType, migrationName, migrationId, versionOnly.FinalizeModel());
        }
    }

    /// <summary>
    /// <c>migrations remove</c> rebuilds the snapshot from the Designer file of
    /// the migration before. From a short one it writes an empty snapshot and says
    /// "Done".
    /// </summary>
    private sealed class NoRemoveScaffolder(MigrationsScaffolderDependencies dependencies)
        : MigrationsScaffolder(dependencies)
    {
        public override MigrationFiles RemoveMigration(
            string projectDir, string? rootNamespace, bool force, string? language, bool dryRun) =>
            throw new OperationException(
                "`dotnet ef migrations remove` does not work here: it would empty the model snapshot, because the " +
                "Designer files hold no model. To undo a migration that has not merged, delete its two files " +
                "(<id>.cs and <id>.Designer.cs) and restore the snapshot with " +
                "`git checkout -- <the context's *ModelSnapshot.cs>`. See docs/migrations.md.");
    }
}
