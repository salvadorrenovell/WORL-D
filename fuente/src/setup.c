/* Native setup for Windows x64; no browser, network client or shell scripts. */
typedef unsigned short W;
typedef unsigned int U;
typedef int I;
typedef void *H;
typedef __UINTPTR_TYPE__ UP;
#define INVALID ((H)(__INTPTR_TYPE__)-1)
typedef struct {U size;W *reserved,*desktop,*title;U x,y,xSize,ySize,xChars,yChars,attrs,flags;unsigned short show,count;unsigned char*ptr;H in,out,err;} Startup;
typedef struct {H process,thread;U pid,tid;} Process;
typedef struct {U size;H desc;I inherit;} Security;
typedef struct {U a;unsigned short b,c;unsigned char d[8];} Guid;
H CreateFileW(const W*,U,U,Security*,U,U,H);
I CloseHandle(H);I WriteFile(H,const void*,U,U*,H);I FlushFileBuffers(H);
I CreateDirectoryW(const W*,H);I RemoveDirectoryW(const W*);I DeleteFileW(const W*);
U GetTempPathW(U,W*);U GetWindowsDirectoryW(W*,U);U GetFileAttributesW(const W*);
I CreateProcessW(const W*,W*,H,H,I,U,H,const W*,Startup*,Process*);U WaitForSingleObject(H,U);I GetExitCodeProcess(H,U*);void ExitProcess(U);
I MessageBoxW(H,const W*,const W*,U);I CoCreateGuid(Guid*);I StringFromGUID2(const Guid*,W*,I);
#ifdef WD_PREBUILT
extern const unsigned char application[];
extern const U application_size;
#else
extern const unsigned char code_model[],code_storage[],code_recovery[],code_graph[],code_continuity[],code_footnotes[],code_images[],code_search[],code_outline[],code_epub[],code_ui[],code_main[],code_editor[],code_tables[],code_shell[],code_nativesections[],code_locale[],locale_table[],manifest[],code_appearance[],code_bookpdf[],code_pdfvector[],code_pdfcomposition[],code_markdownimport[],code_proofreading[],code_storyboard[],code_storystructure[],code_novellibrary[],code_libraryworkspace[],code_sagaworkspace[],code_sagadocument[],code_studiotools[],code_workshop[],code_narrativedraft[],import_sheet[],epub_sheet[],app_icon[];
extern const U code_model_size,code_storage_size,code_recovery_size,code_graph_size,code_continuity_size,code_footnotes_size,code_images_size,code_search_size,code_outline_size,code_epub_size,code_ui_size,code_main_size,code_editor_size,code_tables_size,code_shell_size,code_nativesections_size,code_locale_size,locale_table_size,manifest_size,code_appearance_size,code_bookpdf_size,code_pdfvector_size,code_pdfcomposition_size,code_markdownimport_size,code_proofreading_size,code_storyboard_size,code_storystructure_size,code_novellibrary_size,code_libraryworkspace_size,code_sagaworkspace_size,code_sagadocument_size,code_studiotools_size,code_workshop_size,code_narrativedraft_size,import_sheet_size,epub_sheet_size,app_icon_size;
static W compiler[32768];
#endif
static W temp[32768],root[32768],file[32768],command[32768],message[32768];
static void cat(W *dest,const W *src){
 U used=0;while(used<32767&&dest[used])used++;
 while(used<32767&&*src)dest[used++]=*src++;
 if(*src||used==32767){MessageBoxW(0,L"La ruta de instalación es demasiado larga.",L"WORL-D",16);ExitProcess(1);return;}
 dest[used]=0;
}
static void copy(W*d,const W*s){*d=0;cat(d,s);}
static void at(const W*name){copy(file,root);cat(file,L"\\");cat(file,name);}
static int emit(const W*name,const unsigned char*data,U size){at(name);H f=CreateFileW(file,0x40000000,0,0,1,128,0);if(f==INVALID)return 0;U n=0;I ok=WriteFile(f,data,size,&n,0)&&n==size&&FlushFileBuffers(f);CloseHandle(f);return ok;}
static U run(const W*bin,const W*args,int logging){
 Startup s={0};s.size=sizeof s;Process p={0};H log=INVALID,nul=INVALID;
 if(logging){Security sec={sizeof sec,0,1};at(L"compilacion.txt");log=CreateFileW(file,0x40000000,1,&sec,2,128,0);nul=CreateFileW(L"NUL",0x80000000,3,&sec,3,128,0);if(log==INVALID||nul==INVALID){if(log!=INVALID)CloseHandle(log);if(nul!=INVALID)CloseHandle(nul);return 1;}s.flags=0x100;s.out=s.err=log;s.in=nul;}
 copy(command,L"\"");cat(command,bin);cat(command,L"\" ");cat(command,args);
 I ok=CreateProcessW(bin,command,0,0,logging,logging?0x08000000:0,0,root,&s,&p);if(log!=INVALID)CloseHandle(log);if(nul!=INVALID)CloseHandle(nul);if(!ok)return 1;
 CloseHandle(p.thread);U result=1;
 if(WaitForSingleObject(p.process,0xffffffff)!=0||!GetExitCodeProcess(p.process,&result))result=1;
 CloseHandle(p.process);return result;
}
void start(void){
#ifndef WD_PREBUILT
 if(MessageBoxW(0,L"Instalar WORL-D para el usuario actual.\n\nEl instalador construirá el programa con los componentes de Windows, comprobará el motor de escritura y añadirá WORL-D al menú Inicio. No requiere Internet.\n\n¿Continuar?",L"WORL-D Escritorio",4|32)!=6)ExitProcess(0);
 if(!GetWindowsDirectoryW(compiler,32767))ExitProcess(1);cat(compiler,L"\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe");
 if(GetFileAttributesW(compiler)==0xffffffff){MessageBoxW(0,L"Esta edición requiere Windows x64 con .NET Framework 4.8 y su compilador de escritorio.",L"WORL-D",16);ExitProcess(1);}
#endif
 Guid g;W id[40]={0};if(CoCreateGuid(&g)<0||!StringFromGUID2(&g,id,40)||!GetTempPathW(32767,temp))ExitProcess(1);
 copy(root,temp);cat(root,L"WORL-D-");cat(root,id);if(!CreateDirectoryW(root,0))ExitProcess(1);
#ifdef WD_PREBUILT
 int ok=emit(L"WORL-D.exe",application,application_size);
 if(!ok){MessageBoxW(0,L"No se pudo extraer la aplicación.",L"WORL-D",16);ExitProcess(1);return;}
#else
 int ok=emit(L"Model.cs",code_model,code_model_size)&&emit(L"ProjectStorage.cs",code_storage,code_storage_size)&&emit(L"RecoveryJournal.cs",code_recovery,code_recovery_size)&&emit(L"NarrativeGraph.cs",code_graph,code_graph_size)&&emit(L"Continuity.cs",code_continuity,code_continuity_size)&&emit(L"Footnotes.cs",code_footnotes,code_footnotes_size)&&emit(L"Images.cs",code_images,code_images_size)&&emit(L"ProjectSearch.cs",code_search,code_search_size)&&emit(L"Outline.cs",code_outline,code_outline_size)&&emit(L"Epub.cs",code_epub,code_epub_size)&&emit(L"Desktop.cs",code_ui,code_ui_size)&&emit(L"Program.cs",code_main,code_main_size)&&emit(L"Editor.cs",code_editor,code_editor_size)&&emit(L"Tables.cs",code_tables,code_tables_size)&&emit(L"Shell.cs",code_shell,code_shell_size)&&emit(L"NativeSections.cs",code_nativesections,code_nativesections_size)&&emit(L"Locale.cs",code_locale,code_locale_size)&&emit(L"Appearance.cs",code_appearance,code_appearance_size)&&emit(L"BookPdf.cs",code_bookpdf,code_bookpdf_size)&&emit(L"PdfVector.cs",code_pdfvector,code_pdfvector_size)&&emit(L"PdfComposition.cs",code_pdfcomposition,code_pdfcomposition_size)&&emit(L"MarkdownImport.cs",code_markdownimport,code_markdownimport_size)&&emit(L"Proofreading.cs",code_proofreading,code_proofreading_size)&&emit(L"StoryBoard.cs",code_storyboard,code_storyboard_size)&&emit(L"StoryStructure.cs",code_storystructure,code_storystructure_size)&&emit(L"NovelLibrary.cs",code_novellibrary,code_novellibrary_size)&&emit(L"LibraryWorkspace.cs",code_libraryworkspace,code_libraryworkspace_size)&&emit(L"NarrativeDraft.cs",code_narrativedraft,code_narrativedraft_size)&&emit(L"Workshop.cs",code_workshop,code_workshop_size)&&emit(L"StudioTools.cs",code_studiotools,code_studiotools_size)&&emit(L"SagaDocument.cs",code_sagadocument,code_sagadocument_size)&&emit(L"SagaWorkspace.cs",code_sagaworkspace,code_sagaworkspace_size)&&emit(L"locales.json",locale_table,locale_table_size)&&emit(L"app.manifest",manifest,manifest_size)&&emit(L"import.xsl",import_sheet,import_sheet_size)&&emit(L"epub.xsl",epub_sheet,epub_sheet_size)&&emit(L"WORL-D.ico",app_icon,app_icon_size);
 if(!ok){MessageBoxW(0,L"No se pudieron extraer los componentes en la carpeta temporal.",L"WORL-D",16);ExitProcess(1);return;}
 if(ok){static W args[32768];GetWindowsDirectoryW(args,32767);copy(message,L"/lib:\"");cat(message,args);cat(message,L"\\Microsoft.NET\\Framework64\\v4.0.30319\\WPF\" ");cat(message,L"/nologo /target:winexe /platform:x64 /optimize+ /debug- /codepage:65001 /win32manifest:app.manifest /win32icon:WORL-D.ico /out:WORL-D.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.IO.Compression.dll /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsFormsIntegration.dll /r:System.Xaml.dll /resource:import.xsl,WorldImport /resource:epub.xsl,WorldEpub /resource:locales.json,WorldLanguages Model.cs ProjectStorage.cs RecoveryJournal.cs NarrativeGraph.cs Continuity.cs Footnotes.cs Images.cs ProjectSearch.cs Outline.cs Epub.cs Desktop.cs Program.cs Editor.cs Tables.cs Shell.cs NativeSections.cs Locale.cs Appearance.cs BookPdf.cs PdfVector.cs PdfComposition.cs MarkdownImport.cs Proofreading.cs StoryBoard.cs StoryStructure.cs NovelLibrary.cs LibraryWorkspace.cs NarrativeDraft.cs Workshop.cs StudioTools.cs SagaDocument.cs SagaWorkspace.cs");ok=run(compiler,message,1)==0;}
 if(!ok){copy(message,L"No se pudo compilar WORL-D. Registro: \n");cat(message,root);cat(message,L"\\compilacion.txt");MessageBoxW(0,message,L"WORL-D",16);ExitProcess(1);return;}
 #endif
 if(ok){static W exe[32768];at(L"WORL-D.exe");copy(exe,file);ok=run(exe,L"--install",0)==0;}
 if(!ok){copy(message,L"Falló el arranque o la instalación de la aplicación. Carpeta de diagnóstico (instalacion.txt si la aplicación pudo iniciarse):\n");cat(message,root);MessageBoxW(0,message,L"WORL-D",16);ExitProcess(1);}
#ifdef WD_PREBUILT
 at(L"WORL-D.exe");DeleteFileW(file);RemoveDirectoryW(root);ExitProcess(0);
#else
 const W*names[]={L"Model.cs",L"ProjectStorage.cs",L"RecoveryJournal.cs",L"NarrativeGraph.cs",L"Continuity.cs",L"Footnotes.cs",L"Images.cs",L"ProjectSearch.cs",L"Outline.cs",L"Epub.cs",L"Desktop.cs",L"Program.cs",L"Editor.cs",L"Tables.cs",L"Shell.cs",L"NativeSections.cs",L"Locale.cs",L"Appearance.cs",L"BookPdf.cs",L"PdfVector.cs",L"PdfComposition.cs",L"MarkdownImport.cs",L"Proofreading.cs",L"StoryBoard.cs",L"StoryStructure.cs",L"NovelLibrary.cs",L"LibraryWorkspace.cs",L"SagaWorkspace.cs",L"NarrativeDraft.cs",L"Workshop.cs",L"StudioTools.cs",L"SagaDocument.cs",L"locales.json",L"app.manifest",L"import.xsl",L"epub.xsl",L"WORL-D.ico",L"WORL-D.exe",L"compilacion.txt"};for(U i=0;i<sizeof(names)/sizeof(names[0]);i++){at(names[i]);DeleteFileW(file);}RemoveDirectoryW(root);ExitProcess(0);
#endif
}
