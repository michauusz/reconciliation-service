using AwesomeAssertions;
using FluentValidation;
using NSubstitute;
using Reconciliation.Application.Messaging;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Runs.CreateRun;
using Reconciliation.Application.Suppliers;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Application;

public sealed class CreateRunTests
{
    private static readonly DateOnly _from = new(2026, 3, 1);
    private static readonly DateOnly _to = new(2026, 3, 31);
    private static readonly DateTimeOffset _now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IReconciliationRunRepository _runs = Substitute.For<IReconciliationRunRepository>();
    private readonly ISupplierRepository _suppliers = Substitute.For<ISupplierRepository>();
    private readonly IOutbox _outbox = Substitute.For<IOutbox>();
    private readonly CreateRunValidator _validator = new();

    [Fact]
    public async Task Valid_command_saves_a_pending_run_together_with_its_message()
    {
        _suppliers.ExistsAsync(TestData.SupplierA, Arg.Any<CancellationToken>()).Returns(true);
        ReconciliationRun? added = null;
        _runs.Add(Arg.Do<ReconciliationRun>(run => added = run));

        var id = await Handle(new CreateRunCommand(_from, _to, TestData.SupplierA));

        added.Should().NotBeNull();
        added!.Id.Should().Be(id);
        added.Status.Should().Be(RunStatus.Pending);
        added.PeriodFrom.Should().Be(_from);
        added.PeriodTo.Should().Be(_to);
        added.SupplierId.Should().Be(TestData.SupplierA);
        added.RequestedAt.Should().Be(_now);
        Received.InOrder(() =>
        {
            _runs.Add(added);
            _outbox.Add(new ReconciliationRequested(id));
            _runs.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public async Task Run_for_all_suppliers_does_not_look_for_a_supplier()
    {
        await Handle(new CreateRunCommand(_from, _to, SupplierId: null));

        await _suppliers.DidNotReceiveWithAnyArgs().ExistsAsync(default, TestContext.Current.CancellationToken);
        await _runs.Received(1).SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Unknown_supplier_is_a_validation_error_and_nothing_is_saved()
    {
        var act = () => Handle(new CreateRunCommand(_from, _to, TestData.SupplierB));

        (await act.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.PropertyName == "SupplierId");
        await _runs.DidNotReceiveWithAnyArgs().SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void One_day_period_is_valid()
    {
        _validator.Validate(new CreateRunCommand(_from, _from, SupplierId: null)).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Invalid_commands_are_rejected_with_the_name_of_the_field()
    {
        FailedFields(new CreateRunCommand(default, _to, null)).Should().Equal("PeriodFrom");
        FailedFields(new CreateRunCommand(_from, default, null)).Should().Equal("PeriodTo");
        FailedFields(new CreateRunCommand(_to, _from, null)).Should().Equal("PeriodTo");
        FailedFields(new CreateRunCommand(_from, _to, Guid.Empty)).Should().Equal("SupplierId");
    }

    private IEnumerable<string> FailedFields(CreateRunCommand command) =>
        _validator.Validate(command).Errors.Select(e => e.PropertyName);

    private Task<Guid> Handle(CreateRunCommand command) =>
        new CreateRunHandler(_runs, _suppliers, _outbox, new FixedTime(_now)).Handle(command, TestContext.Current.CancellationToken);
}
