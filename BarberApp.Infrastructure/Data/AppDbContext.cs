using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using BarberApp.Domain.Entities;
using BarberApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BarberApp.Infrastructure.Data
{
    public class AppDbContext : IdentityDbContext<ApplicationUser>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<Barbeiro> Barbeiros => Set<Barbeiro>();
        public DbSet<Cliente> Clientes => Set<Cliente>();
        public DbSet<Servico> Servicos => Set<Servico>();
        public DbSet<Agendamento> Agendamentos => Set<Agendamento>();
        public DbSet<Pagamento> Pagamentos => Set<Pagamento>();
        public DbSet<ConexaoMercadoPago> ConexoesMercadoPago => Set<ConexaoMercadoPago>();
        public DbSet<DisponibilidadeBarbeiro> DisponibilidadesBarbeiros => Set<DisponibilidadeBarbeiro>();

        public DbSet< ExcecaoAgenda> ExcecoesAgenda => Set<ExcecaoAgenda>();
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder); // importante — inicializa tabelas do Identity

            modelBuilder.Entity<ConexaoMercadoPago>(e =>
            {
                e.ToTable("ConexoesMercadoPago", table =>
                    table.HasCheckConstraint("CK_ConexoesMercadoPago_UnicaInstalacao", "\"Id\" = 1"));
                e.HasKey(c => c.Id);
                e.Property(c => c.Id).ValueGeneratedNever();
                e.Property(c => c.AdministradorId).IsRequired().HasMaxLength(450);
                e.Property(c => c.TokensProtegidos).IsRequired();
                e.Property(c => c.RequerReautorizacao).HasDefaultValue(false);
            });

            // Barbeiro
            modelBuilder.Entity<Barbeiro>(e =>
            {
                e.HasKey(b => b.Id);
                e.Property(b => b.Nome).IsRequired().HasMaxLength(100);
                e.Property(b => b.Telefone).IsRequired().HasMaxLength(20);
            });
            // Servico
            modelBuilder.Entity<Servico>(e =>
            {
                e.HasKey(s => s.Id);
                e.Property(s => s.Nome).IsRequired().HasMaxLength(100);
                e.Property(s => s.Preco).HasColumnType("decimal(10,2)");
            });
            // Cliente
            modelBuilder.Entity<Cliente>(e =>
            {
                e.HasKey(c => c.Id);
                e.Property(c => c.Nome).IsRequired().HasMaxLength(100);
                e.Property(c => c.Email).IsRequired().HasMaxLength(150);
                e.HasIndex(c => c.Email).IsUnique();

            });

            // Agendamento
            modelBuilder.Entity<Agendamento>(e =>
            {
                e.HasKey(a => a.Id);
                e.ToTable("Agendamentos", table =>
                {
                    table.HasCheckConstraint("CK_Agendamentos_PrecoAgendadoPositivo",
                        "\"PrecoAgendado\" IS NULL OR \"PrecoAgendado\" > 0");
                    table.HasCheckConstraint("CK_Agendamentos_DuracaoAgendadaValida",
                        "\"DuracaoAgendadaMinutos\" IS NULL OR \"DuracaoAgendadaMinutos\" BETWEEN 1 AND 480");
                });
                e.Property(a => a.PrecoAgendado).HasColumnType("numeric(10,2)");

                e.HasOne(a => a.Cliente)
                   .WithMany()
                   .HasForeignKey(a => a.ClienteId)
                   .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(a => a.Barbeiro)
                    .WithMany()
                    .HasForeignKey(a => a.BarbeiroId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(a => a.Servico)
                    .WithMany()
                    .HasForeignKey(a => a.ServicoId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.Property(a => a.Status)
                    .HasConversion<string>();
            });

            modelBuilder.Entity<Pagamento>(e =>
            {
                e.HasKey(p => p.Id);

                e.HasOne(p => p.Agendamento)
                    .WithOne()
                    .HasForeignKey<Pagamento>(p => p.AgendamentoId)
                    .OnDelete(DeleteBehavior.Cascade);

                e.Property(p => p.Valor)
                .HasColumnType("numeric(10,2)");
                e.Property(p => p.Status)
                    .HasConversion<string>();
            });

            modelBuilder.Entity<DisponibilidadeBarbeiro>(e =>
            {
                e.HasKey(d => d.Id);
                e.HasOne(d => d.Barbeiro)
                .WithMany()
                .HasForeignKey(d => d.BarbeiroId)
                .OnDelete(DeleteBehavior.Cascade);

                e.Property(d => d.DiaSemana).HasConversion<string>();

                // Garante que cada Barbeiro Tem só uma entreda por dia
                e.HasIndex(d => new { d.BarbeiroId, d.DiaSemana }).IsUnique();
            });

            modelBuilder.Entity<ExcecaoAgenda>(e =>
            {
                e.HasKey(x => x.Id);

                e.HasOne(x => x.Barbeiro)
                 .WithMany()
                 .HasForeignKey(x => x.BarbeiroId)
                 .OnDelete(DeleteBehavior.Cascade);

                e.Property(x => x.Data).HasColumnType("date");

                // Uma exeção por barbeiro por data
                e.HasIndex(x => new { x.BarbeiroId, x.Data }).IsUnique();
            });

        }

    }
}
