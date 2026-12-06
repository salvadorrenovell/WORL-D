<xsl:stylesheet version="1.0"
    xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
    xmlns="http://www.w3.org/1999/xhtml"
    xmlns:epub="http://www.idpf.org/2007/ops"
    xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    exclude-result-prefixes="w wp a r">
  <xsl:output method="xml" encoding="utf-8" omit-xml-declaration="yes"/>
  <xsl:key name="image" match="media" use="@id"/>
  <xsl:template match="/chapter">
    <html lang="{@lang}" xml:lang="{@lang}">
      <head><title><xsl:value-of select="@title"/></title>
        <link rel="stylesheet" href="../book.css"/>
      </head>
      <body><section epub:type="chapter" id="chapter">
        <xsl:if test="@act!=''"><p class="act"><xsl:value-of select="@act"/></p></xsl:if>
        <h1><xsl:value-of select="@title"/></h1>
        <xsl:apply-templates select="w:p|bullet-list|w:tbl"/>
        <xsl:if test="w:footnote">
          <section class="notes" epub:type="footnotes">
            <h2><xsl:value-of select="@notesTitle"/></h2>
            <xsl:apply-templates select="w:footnote"/>
          </section>
        </xsl:if>
      </section></body>
    </html>
  </xsl:template>
  <xsl:template match="w:tbl">
    <div class="table-wrap">
      <table><tbody><xsl:for-each select="w:tr">
        <tr><xsl:for-each select="w:tc">
          <td><xsl:if test="w:tcPr/w:gridSpan">
            <xsl:attribute name="colspan"><xsl:value-of select="w:tcPr/w:gridSpan/@w:val"/></xsl:attribute>
          </xsl:if><xsl:apply-templates select="w:p"/></td>
        </xsl:for-each></tr>
      </xsl:for-each></tbody></table>
    </div>
  </xsl:template>
  <xsl:template match="bullet-list">
    <ul><xsl:for-each select="w:p">
      <li><xsl:call-template name="paragraph"/><xsl:apply-templates select="w:r"/></li>
    </xsl:for-each></ul>
  </xsl:template>
  <xsl:template match="w:p">
    <p><xsl:call-template name="paragraph"/><xsl:apply-templates select="w:r"/>
      <xsl:if test="not(w:r)"><br/></xsl:if>
    </p>
  </xsl:template>
  <xsl:template name="paragraph">
    <xsl:if test="w:pPr/w:pageBreakBefore"><xsl:attribute name="class">page-break</xsl:attribute></xsl:if>
    <xsl:variable name="alignment" select="w:pPr/w:jc/@w:val"/>
    <xsl:if test="$alignment='center' or $alignment='right' or $alignment='both'">
      <xsl:attribute name="style">text-align:<xsl:choose>
        <xsl:when test="$alignment='both'">justify</xsl:when><xsl:otherwise><xsl:value-of select="$alignment"/></xsl:otherwise>
      </xsl:choose>;</xsl:attribute>
    </xsl:if>
  </xsl:template>
  <xsl:template match="w:r">
    <xsl:choose>
      <xsl:when test="w:drawing or w:footnoteReference">
        <xsl:apply-templates select="w:drawing|w:footnoteReference"/>
      </xsl:when>
      <xsl:when test="w:footnoteRef"><strong><xsl:value-of select="ancestor::w:footnote[1]/@w:id"/></strong></xsl:when>
      <xsl:otherwise>
        <xsl:variable name="format" select="w:rPr"/>
        <xsl:variable name="ink" select="$format/w:color/@w:val"/>
        <xsl:variable name="shade" select="$format/w:shd/@w:fill"/>
        <xsl:variable name="hex" select="'0123456789abcdefABCDEF'"/>
        <xsl:variable name="style">
          <xsl:if test="$format/w:b">font-weight:bold;</xsl:if>
          <xsl:if test="$format/w:i">font-style:italic;</xsl:if>
          <xsl:if test="$format/w:u or $format/w:strike">text-decoration:<xsl:if test="$format/w:u">underline</xsl:if>
            <xsl:if test="$format/w:strike"><xsl:if test="$format/w:u"><xsl:text> </xsl:text></xsl:if>line-through</xsl:if>;</xsl:if>
          <xsl:if test="number($format/w:sz/@w:val) &gt;= 8 and number($format/w:sz/@w:val) &lt;= 200 and number($format/w:sz/@w:val)!=26">
            font-size:<xsl:value-of select="format-number(number($format/w:sz/@w:val) div 26,'0.###')"/>em;
          </xsl:if>
          <xsl:if test="string-length($ink)=6 and translate($ink,$hex,'')='' and $ink!='000000'">color:#<xsl:value-of select="$ink"/>;</xsl:if>
          <xsl:if test="string-length($shade)=6 and translate($shade,$hex,'')=''">background-color:#<xsl:value-of select="$shade"/>;</xsl:if>
        </xsl:variable>
        <span class="text"><xsl:if test="normalize-space($style)!=''"><xsl:attribute name="style"><xsl:value-of select="normalize-space($style)"/></xsl:attribute></xsl:if>
          <xsl:apply-templates select="w:t|w:tab|w:br"/>
        </span>
      </xsl:otherwise>
    </xsl:choose>
  </xsl:template>
  <xsl:template match="w:t"><xsl:value-of select="."/></xsl:template>
  <xsl:template match="w:tab"><xsl:text>&#x9;</xsl:text></xsl:template>
  <xsl:template match="w:br"><br/></xsl:template>
  <xsl:template match="w:drawing">
    <xsl:variable name="asset" select="key('image',.//a:blip/@r:embed)"/>
    <xsl:if test="not($asset)"><xsl:message terminate="yes">Falta una ilustración en el EPUB.</xsl:message></xsl:if>
    <xsl:variable name="description" select="wp:inline/wp:docPr/@descr"/>
    <img src="../{$asset/@href}">
      <xsl:attribute name="alt"><xsl:choose>
        <xsl:when test="normalize-space($description)!=''"><xsl:value-of select="$description"/></xsl:when>
        <xsl:otherwise><xsl:value-of select="wp:inline/wp:docPr/@name"/></xsl:otherwise>
      </xsl:choose></xsl:attribute>
      <xsl:if test="number(wp:inline/wp:extent/@cx) &gt;= 9525 and number(wp:inline/wp:extent/@cy) &gt;= 9525">
        <xsl:attribute name="width"><xsl:value-of select="format-number(number(wp:inline/wp:extent/@cx) div 9525,'0')"/></xsl:attribute>
        <xsl:attribute name="height"><xsl:value-of select="format-number(number(wp:inline/wp:extent/@cy) div 9525,'0')"/></xsl:attribute>
      </xsl:if>
    </img>
  </xsl:template>
  <xsl:template match="w:footnoteReference">
    <sup><a epub:type="noteref" role="doc-noteref" id="ref-{@w:id}" href="#note-{@w:id}"><xsl:value-of select="@w:id"/></a></sup>
  </xsl:template>
  <xsl:template match="w:footnote">
    <aside epub:type="footnote" id="note-{@w:id}">
      <xsl:apply-templates select="w:p"/>
      <p><a href="#ref-{@w:id}" aria-label="{/chapter/@returnTitle}">↩&#xA0;<xsl:value-of select="@w:id"/></a></p>
    </aside>
  </xsl:template>
</xsl:stylesheet>
