/* Runs the production setup control flow with simulated Windows services.
   Data and file identity in the actual PE are checked separately by verify.py. */
#include <assert.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define start installer_main
#include "../src/setup.c"
#undef start
#define FIXTURE(n) const unsigned char n[]={3,4,5};const U n##_size=3
#ifdef WD_PREBUILT
FIXTURE(application);
#else
FIXTURE(code_model);FIXTURE(code_storage);FIXTURE(code_recovery);FIXTURE(code_graph);FIXTURE(code_continuity);FIXTURE(code_footnotes);FIXTURE(code_images);FIXTURE(code_search);FIXTURE(code_outline);FIXTURE(code_epub);FIXTURE(code_ui);FIXTURE(code_main);FIXTURE(code_editor);FIXTURE(code_tables);
FIXTURE(code_appearance);FIXTURE(code_bookpdf);FIXTURE(code_pdfvector);FIXTURE(code_pdfcomposition);FIXTURE(code_markdownimport);FIXTURE(code_proofreading);FIXTURE(code_storyboard);FIXTURE(code_storystructure);FIXTURE(code_novellibrary);FIXTURE(code_libraryworkspace);FIXTURE(code_sagaworkspace);FIXTURE(code_sagadocument);FIXTURE(code_narrativedraft);FIXTURE(code_workshop);FIXTURE(code_studiotools);
FIXTURE(code_shell);FIXTURE(code_nativesections);FIXTURE(code_locale);FIXTURE(locale_table);FIXTURE(manifest);FIXTURE(import_sheet);FIXTURE(epub_sheet);FIXTURE(app_icon);
#endif

enum Mode{NORMAL,CANCEL,MISSING,DISKFULL,COMPILER,APPFAIL,WAITFAIL};
static enum Mode mode;
static unsigned writes,launches,deletes,removed,exit_code,dialogs;
static jmp_buf stop;
static char narrow[32768];
static const char* ascii(const W*s){size_t i;for(i=0;s[i]&&i<sizeof(narrow)-1;i++)narrow[i]=s[i]<128?(char)s[i]:'?';narrow[i]=0;return narrow;}
H CreateFileW(const W*path,U a,U b,Security*c,U disposition,U f,H g){
 assert(path&&*path);return (H)(uintptr_t)(disposition==1?10:12);
}
I CloseHandle(H h){return 1;}
I WriteFile(H h,const void*p,U n,U*actual,H e){assert(h==(H)10&&n==3);writes++;*actual=mode==DISKFULL&&writes==(
#ifdef WD_PREBUILT
1
#else
3
#endif
)?0:n;return 1;}
I FlushFileBuffers(H h){return 1;}
I CreateDirectoryW(const W*s,H h){assert(strstr(ascii(s),"WORL-D-")!=NULL);return 1;}
I RemoveDirectoryW(const W*s){removed++;return 1;}
I DeleteFileW(const W*s){deletes++;return 1;}
U GetTempPathW(U cap,W*s){copy(s,L"C:\\Users\\A B\\Temp\\");return 18;}
U GetWindowsDirectoryW(W*s,U cap){copy(s,L"C:\\Windows");return 10;}
U GetFileAttributesW(const W*s){return mode==MISSING?0xffffffff:128;}
I CreateProcessW(const W*bin,W*cmd,H a,H b,I inherit,U flags,H env,const W*cwd,Startup*si,Process*p){
 launches++;assert(si->size==sizeof(*si)&&cwd&&*cwd);
#ifdef WD_PREBUILT
 assert(launches==1 && writes==1 && !inherit);
 assert(strstr(ascii(bin),"WORL-D.exe"));
 assert(strstr(ascii(cmd),"\" --install"));
#else
 if(launches==1){
  assert(strstr(ascii(bin),"csc.exe")&&writes==37);
  const char*line=ascii(cmd);assert(line[0]=='"'&&strstr(line,"/resource:import.xsl,WorldImport")&&strstr(line,"ProjectStorage.cs")&&strstr(line,"RecoveryJournal.cs")&&strstr(line,"NarrativeGraph.cs")&&strstr(line,"Continuity.cs")&&strstr(line,"Footnotes.cs")&&strstr(line,"Images.cs")&&strstr(line,"ProjectSearch.cs")&&strstr(line,"Outline.cs")&&strstr(line,"Epub.cs")&&strstr(line,"/resource:epub.xsl,WorldEpub")&&strstr(line,"Shell.cs")&&strstr(line,"NativeSections.cs")&&strstr(line,"Tables.cs")&&strstr(line,"Locale.cs")&&strstr(line,"/resource:locales.json,WorldLanguages"));
  assert(strstr(line,"BookPdf.cs")&&strstr(line,"StoryBoard.cs")&&strstr(line,"MarkdownImport.cs")&&strstr(line,"Proofreading.cs"));
  assert(strstr(line,"/win32manifest:app.manifest")&&inherit&&si->out==si->err);
 }else{assert(launches==2&&!inherit);assert(strstr(ascii(cmd),"\" --install"));}
#endif
 p->thread=(H)14;p->process=(H)15;return 1;
}
U WaitForSingleObject(H h,U t){return mode==WAITFAIL?0xffffffff:0;}
I GetExitCodeProcess(H h,U*out){
#ifdef WD_PREBUILT
 *out=mode==APPFAIL;
#else
 *out=(mode==COMPILER&&launches==1)||(mode==APPFAIL&&launches==2);
#endif
 return 1;
}
void ExitProcess(U code){exit_code=code;longjmp(stop,1);}
I MessageBoxW(H h,const W*message,const W*name,U style){dialogs++;return style==(4|32)&&mode==CANCEL?7:6;}
I CoCreateGuid(Guid*g){memset(g,0,sizeof(*g));return 0;}
I StringFromGUID2(const Guid*g,W*s,I cap){copy(s,L"{test}");return 7;}

int main(void){
 for(mode=NORMAL;mode<=WAITFAIL;mode++){
#ifdef WD_PREBUILT
  if(mode==COMPILER)continue;
#endif
  writes=launches=deletes=removed=dialogs=0;exit_code=9;
  if(setjmp(stop)==0)installer_main();
#ifdef WD_PREBUILT
  int passed=mode==NORMAL||mode==MISSING||mode==CANCEL;
  assert(exit_code==(passed||mode==CANCEL?0:1));
  assert(launches==(mode==DISKFULL?0u:1u));
  assert(removed==(passed?1u:0u));assert(deletes==(passed?1u:0u));
#else
  assert(exit_code==(mode==NORMAL||mode==CANCEL?0:1));
  assert(launches==(mode==NORMAL||mode==APPFAIL?2u:mode==COMPILER||mode==WAITFAIL?1u:0u));
  assert(removed==(mode==NORMAL?1u:0u));assert(deletes==(mode==NORMAL?39u:0u));
#endif
 }
#ifdef WD_PREBUILT
 puts("OK: 6 recorridos del instalador precompilado, sin invocar el compilador.");
#else
 puts("OK: 7 recorridos del instalador, con API de Windows simulada.");
#endif
 return 0;
}
