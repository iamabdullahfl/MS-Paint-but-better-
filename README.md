# MS Paint — A Raster Graphics Editor

A Windows desktop graphics editor built with C# and Windows Forms. The project combines an interactive drawing interface with classic rasterization algorithms, editable shape objects, and 2D geometric transformations.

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
├── Program.cs           # Windows Forms entry point
├── MsPaint.csproj       # .NET Windows Forms project configuration
├── EditorUI.cs          # Interface construction and interaction wiring
└── CircleRectangular.cs # Shape model, drawing tools and graphics algorithms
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

This project is intended to demonstrate computer-graphics concepts in a usable desktop editor. It is not a claim of feature-for-feature compatibility with Microsoft Paint.

## Current repository notes

The solution currently keeps most graphics/editor implementation in the main source files. The next maintainability improvement would be to split the document model, raster algorithms, tools, and UI into focused modules while preserving the existing behavior.
