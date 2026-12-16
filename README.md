# MS Paint — A Raster Graphics Editor

A Windows desktop graphics editor built with C# and Windows Forms. The project combines an interactive drawing interface with classic rasterization algorithms, editable shape objects, and 2D geometric transformations.

![Graphics editor architecture](docs/graphics-editor-architecture.svg)

*The image above is an architecture illustration based on the source code, not a captured application screenshot.*

![Illustrative editor interface](docs/editor-interface-concept.svg)

*Interface concept for documentation. This is not a screenshot captured from the running WinForms application.*

## Highlights

- Drawing tools for freehand pencil, lines, rectangles, rounded rectangles, squares, ellipses, circles, polygons, triangles, quadrilaterals, arcs, sectors, half-circles, quarter-circles, and segments.
- Raster algorithm options: DDA, Bresenham line drawing, midpoint circle, Bresenham circle, and midpoint ellipse.
- Shape styling with border color, fill color, line width/style, solid and patterned fills.
- Editable shape records with visibility/lock state and stored geometric properties.
- 2D affine transformations supporting translation, rotation, scaling, reflection, and shearing.
- File operations, image import/export, selection/editing tools, clipboard actions, zoom, grid, and ruler controls.

## Computer graphics concepts

The editor is designed to demonstrate how raster algorithms and geometric transformations work together. A shape retains its source geometry and selected rasterization algorithm; an affine matrix transforms its points into document coordinates.

## Technology

- C#
- .NET 10 for Windows
- Windows Forms
- System.Drawing

## Project structure

```text
.
├── Program.cs
├── MsPaint.csproj
├── EditorUI.cs
└── CircleRectangular.cs
```

## Run

On Windows with the .NET 10 SDK installed:

```powershell
dotnet restore
dotnet build -c Release
dotnet run
```

To create a release build:

```powershell
dotnet publish -c Release
```

## Academic context

This project demonstrates computer-graphics concepts in a usable desktop editor. It is not a claim of feature-for-feature compatibility with Microsoft Paint.

## Next engineering steps

The current implementation keeps much of the editor and graphics logic in a small number of source files. A future refactor could separate the document model, raster algorithms, tools, and UI while preserving existing behavior. The repository also contains a Visual Studio user-specific project settings file; it should remain local rather than being committed by contributors.
