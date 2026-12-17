using System.Threading;
using System.Windows;
using System.Windows.Controls;
using FmEditor.App;
using FmEditor.App.ViewModels;
using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class MassEditInputTests
{
    [Fact]
    public void Value_input_updates_the_preview_model_immediately()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new global::FmEditor.App.App();
                app.InitializeComponent();
                var window = new MainWindow();
                var template = (DataTemplate)window.Resources[new DataTemplateKey(typeof(MassEditViewModel))];
                var viewModel = new MassEditViewModel(new TestMassEditor(), _ => { }, () => Task.CompletedTask);
                var presenter = new ContentPresenter { Content = viewModel, ContentTemplate = template };
                window.Content = presenter;
                window.ApplyTemplate();
                presenter.ApplyTemplate();
                var input = (TextBox)template.FindName("MassEditValueInput", presenter);

                input.Text = "25";

                Assert.Equal("25", viewModel.ValueText);
                Assert.Contains("25", viewModel.Preview);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    private sealed class TestMassEditor : IMassEditor
    {
        public string Noun => "players";
        public IReadOnlyList<string> FieldNames => ["Value"];
        public int TargetCount => 1;
        public bool CanUndo => false;
        public string Preview(int fieldIndex, MassOp op, long value) => $"Preview {value}";
        public MassResult Apply(int fieldIndex, MassOp op, long value) => new(1, 0, 0, null);
        public MassResult Undo() => new(0, 0, 0, null);
    }
}
