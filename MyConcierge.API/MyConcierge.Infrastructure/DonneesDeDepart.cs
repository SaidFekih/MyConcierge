using Microsoft.EntityFrameworkCore;
using MyConcierge.Domain.Models;

namespace MyConcierge.Infrastructure
{
    // Données de départ : les types dont l'application a besoin dans une base neuve.
    // Au démarrage de l'API, chaque type absent est ajouté. Les types qui existent déjà ne sont pas touchés.
    // Pour ajouter un type de départ, ajoute une ligne dans la liste ci-dessous.
    public static class DonneesDeDepart
    {
        private static readonly List<ReferenceType> TypesDeDepart = new()
        {
            new ReferenceType { Nom = "Appartement", Categorie = "Unite" },
            new ReferenceType { Nom = "Chambre", Categorie = "Unite" },
            new ReferenceType { Nom = "Parking", Categorie = "Unite" },
            new ReferenceType { Nom = "Propriétaire", Categorie = "Utilisateur" },
            new ReferenceType { Nom = "Locataire", Categorie = "Utilisateur" }
        };

        public static async Task AjouterLesTypesAbsentsAsync(AppDbContext context)
        {
            foreach (var type in TypesDeDepart)
            {
                var existeDeja = await context.ReferenceTypes
                    .AnyAsync(existant => existant.Nom == type.Nom && existant.Categorie == type.Categorie);

                if (!existeDeja)
                    context.ReferenceTypes.Add(new ReferenceType { Nom = type.Nom, Categorie = type.Categorie });
            }

            await context.SaveChangesAsync();
        }
    }
}
