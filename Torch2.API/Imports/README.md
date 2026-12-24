# Importing servers from other programs

"Import from Torch" on the website's Servers page. It is kept apart, so that it can be removed when nobody needs it any more.

To hide it without changing code, remove `TorchServerImporter`. Without an importer there is no button, and the manager refuses imports.

To remove all of it, delete these:

- `Torch2.API/Imports`
- `Torch2.Manager/Imports` and `Tests/Torch2.Manager.Tests/ImportTests.cs`
- `Torch2.Web/Services/Import`, `Torch2.Web/Components/Import` and `Tests/Torch2.Web.Tests/ServerImportTests.cs`
- `LegacyTorch/Torch2.LegacyTorch.Format/TorchServerImporter.cs` and `LegacyTorch/Torch2.LegacyTorch.Tests/TorchServerImporterTests.cs`
- `Wiki/Moving-from-Torch.md` and `Wiki/images/import-*.png`

Then remove the lines that use them. A build names the ones in the code:

- `Torch2.API/Games/GameDescriptor.cs`: `Imports`
- `Torch2.Manager/Program.cs` and `Torch2.Manager/Panel/OperationHandler.cs`: `ImportService` and the `import` case
- `Torch2.Web/Program.cs`: `ServerImports`
- `Torch2.Web/Services/Accounts/OperationRules.cs`: the rule for `ImportOperations`
- `Torch2.Web/Components/Pages/Instances.razor`: `ImportServerButton`, twice
- `Tests/Screenshots`: the pictures that start with `import-`, and their data in `MadeUp.cs`
  Take `servers` again afterwards.
- `Wiki/_Sidebar.md`, `Wiki/Old-Torch-plugins.md`, `LegacyTorch/README.md`: the links

Servers that were imported are normal servers and stay as they are.
