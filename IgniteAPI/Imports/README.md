# Importing servers from other programs

"Import from Torch" on the website's Servers page. It is kept apart, so that it can be removed when nobody needs it any more.

To hide it without changing code, remove `TorchServerImporter`. Without an importer there is no button, and the manager refuses imports.

To remove all of it, delete these:

- `IgniteAPI/Imports`
- `IgniteManager/Imports` and `Tests/IgniteManager.Tests/ImportTests.cs`
- `IgniteWebUI/Services/Import`, `IgniteWebUI/Components/Import` and `Tests/IgniteWebUI.Tests/ServerImportTests.cs`
- `LegacyTorch/Torch2.LegacyTorch.Format/TorchServerImporter.cs` and `LegacyTorch/Torch2.LegacyTorch.Tests/TorchServerImporterTests.cs`
- `Wiki/Moving-from-Torch.md` and `Wiki/images/import-*.png`

Then remove the lines that use them. A build names the ones in the code:

- `IgniteAPI/Games/GameDescriptor.cs`: `Imports`
- `IgniteManager/Program.cs` and `IgniteManager/Panel/OperationHandler.cs`: `ImportService` and the `import` case
- `IgniteWebUI/Program.cs`: `ServerImports`
- `IgniteWebUI/Services/Accounts/OperationRules.cs`: the rule for `ImportOperations`
- `IgniteWebUI/Components/Pages/Instances.razor`: `ImportServerButton`, twice
- `Tests/Screenshots`: the pictures that start with `import-`, and their data in `MadeUp.cs`
  Take `servers` again afterwards.
- `Wiki/_Sidebar.md`, `Wiki/Old-Torch-plugins.md`, `LegacyTorch/README.md`: the links

Servers that were imported are normal servers and stay as they are.
