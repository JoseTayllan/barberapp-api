using BarberApp.Application.DTOs;
using FluentValidation;

namespace BarberApp.Application.Validators;

public sealed class AlterarPrecoServicoValidator : AbstractValidator<AlterarPrecoServicoRequest>
{
    public AlterarPrecoServicoValidator()
    {
        RuleFor(x => x.Preco)
            .GreaterThan(0).WithMessage("Preço deve ser maior que zero.")
            .PrecisionScale(10, 2, true).WithMessage("Preço deve ter até oito dígitos inteiros e duas casas decimais.");
    }
}
