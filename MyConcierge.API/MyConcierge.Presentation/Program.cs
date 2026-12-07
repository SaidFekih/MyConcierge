using MyConcierge.Application.Services;
using MyConcierge.Domain.Interfaces;
using MyConcierge.Infrastructure;
using MyConcierge.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using MyConcierge.Domain.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using MyConcierge.Presentation.Securite;
using System.Text;
using System.Threading.RateLimiting;

// PostgreSQL : on garde les dates telles quelles (sans fuseau), comme avant avec SQL Server.
// Sans ce réglage, PostgreSQL refuse les dates qui ne sont pas en UTC (contrats, suppressions).
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);

// Ajouter les services pour l'API
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    // Bouton Authorize dans Swagger : on colle le jeton reçu de POST /api/auth/connexion
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Colle ici le jeton reçu de POST /api/auth/connexion"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// Active les Controllers
builder.Services.AddControllers(); 

// Ajouter la connexion à la base de données
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        // La base gratuite (Neon) s'endort : on réessaie quelques fois si elle se réveille encore
        npgsql => npgsql.EnableRetryOnFailure(3)));

// Ajouter les services et repositories
builder.Services.AddScoped<IReferenceTypeRepository, ReferenceTypeRepository>();
builder.Services.AddScoped<ReferenceTypeRepository>();
builder.Services.AddScoped<IUtilisateurRepository, UtilisateurRepository>();
builder.Services.AddScoped<UtilisateurRepository>();
builder.Services.AddScoped<IUniteRepository, UniteRepository>();
builder.Services.AddScoped<UniteRepository>();
builder.Services.AddScoped<IContratsLocationRepository, ContratsLocationRepository>();
builder.Services.AddScoped<ContratsLocationRepository>();
builder.Services.AddScoped<IPaiementRepository, PaiementRepository>();
builder.Services.AddScoped<PaiementRepository>();
builder.Services.AddScoped<ReferenceTypeService>();
builder.Services.AddScoped<ContratsLocationService>();
builder.Services.AddScoped<UniteService>();
builder.Services.AddScoped<UtilisateurService>();
builder.Services.AddScoped<PaiementService>();

// Comptes et connexion
builder.Services.AddScoped<ICompteRepository, CompteRepository>();
builder.Services.AddScoped<CompteService>();
builder.Services.AddScoped<JetonJwtService>();

// La clé secrète des jetons n'est jamais dans le code : elle vient des secrets (dotnet user-secrets) ou du serveur
var cleJwt = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(cleJwt) || cleJwt.Length < 32)
    throw new InvalidOperationException("La clé Jwt:Key est manquante ou trop courte (32 caractères minimum). Ajoute-la dans les secrets utilisateur du projet.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // on garde les noms du jeton (sub, email...)
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Emetteur"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cleJwt)),
            ValidateLifetime = true
        };
    });

// Toutes les routes exigent une connexion, sauf celles marquées [AllowAnonymous]
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

// 5 essais de connexion par minute et par adresse IP
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("connexion", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "inconnue",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
});

// CORS : le site (Cloudflare Pages) a une autre adresse que l'API, l'API doit donc l'autoriser.
// Cors:Origines = adresses du site autorisées, séparées par des virgules (variable Cors__Origines sur le serveur).
// En développement, le proxy de Vite rend le CORS inutile : on laisse la liste vide.
var originesAutorisees = (builder.Configuration["Cors:Origines"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(origine => origine.TrimEnd('/'))
    .ToArray();

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(originesAutorisees).AllowAnyHeader().AllowAnyMethod()));

// Derrière le proxy de l'hébergeur (Render) : on lit la vraie adresse IP du visiteur et le protocole (https)
// que le proxy transmet. Sans ça, la limite d'essais de connexion verrait toujours la même adresse (celle du proxy).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});


var app = builder.Build();

app.UseForwardedHeaders();

// Activer Swagger en mode développement seulement
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    app.MapGet("/", () => Results.Redirect("/swagger/index.html")).AllowAnonymous();

    // En ligne, c'est l'hébergeur qui gère le HTTPS
    app.UseHttpsRedirection();
}
else
{
    app.MapGet("/", () => "MyConcierge API").AllowAnonymous();
}

// Adresse de vérification : l'hébergeur l'appelle pour savoir que l'API répond
app.MapGet("/sante", () => "OK").AllowAnonymous();

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Active les routes pour Swagger
app.MapControllers();

// Au démarrage : on applique les migrations en attente (base neuve ou mise à jour), on ajoute les types de départ absents,
// puis le premier compte s'il n'existe encore aucun compte (réglage CompteInitial dans les secrets)
using (var portee = app.Services.CreateScope())
{
    try
    {
        var contexte = portee.ServiceProvider.GetRequiredService<AppDbContext>();
        await contexte.Database.MigrateAsync();
        await DonneesDeDepart.AjouterLesTypesAbsentsAsync(contexte);

        var compteService = portee.ServiceProvider.GetRequiredService<CompteService>();
        var erreur = await compteService.CreerCompteInitialSiNecessaireAsync(
            app.Configuration["CompteInitial:Nom"],
            app.Configuration["CompteInitial:Courriel"],
            app.Configuration["CompteInitial:MotDePasse"]);

        if (erreur != null)
            app.Logger.LogWarning("Aucun compte n'existe et le compte initial n'a pas pu être créé : {Erreur}", erreur);
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Impossible de préparer la base de données (migrations, données de départ ou compte initial). La connexion à la base est-elle correcte ?");
    }
}

// Lancer l'application
app.Run();
