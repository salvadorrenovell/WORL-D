@echo off
setlocal
cd /d "%~dp0.."
set "WDCOMPILER=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%WDCOMPILER%" exit /b 1
if not exist dist mkdir dist
"%WDCOMPILER%" /lib:"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF" /nologo /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsFormsIntegration.dll /r:System.Xaml.dll /resource:src\import.xsl,WorldImport /resource:src\epub.xsl,WorldEpub /resource:src\locales.json,WorldLanguages /target:winexe /platform:x64 /optimize+ /debug- /codepage:65001 /win32manifest:src\app.manifest /win32icon:art\WORL-D.ico /out:dist\WORL-D.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.IO.Compression.dll src\Model.cs src\ProjectStorage.cs src\RecoveryJournal.cs src\NarrativeGraph.cs src\Continuity.cs src\Footnotes.cs src\Images.cs src\ProjectSearch.cs src\Outline.cs src\Epub.cs src\Desktop.cs src\Program.cs src\Editor.cs src\Tables.cs src\Shell.cs src\NativeSections.cs src\Locale.cs src\Appearance.cs src\BookPdf.cs src\PdfVector.cs src\PdfComposition.cs src\MarkdownImport.cs src\Proofreading.cs src\StoryBoard.cs src\StoryStructure.cs src\NovelLibrary.cs src\LibraryWorkspace.cs src\SagaWorkspace.cs src\NarrativeDraft.cs src\Workshop.cs src\StudioTools.cs src\SagaDocument.cs
exit /b %errorlevel%
