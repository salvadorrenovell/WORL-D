<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" exclude-result-prefixes="w mc wp a pic r">
<xsl:output method="xml" encoding="utf-8" omit-xml-declaration="yes"/>
<xsl:key name="styles" match="w:style" use="@w:styleId"/>
<xsl:key name="usage" match="w:body//w:pPr/w:pStyle" use="@w:val"/>
<xsl:variable name="defaults" select="//w:docDefaults/w:pPrDefault/w:pPr | //w:docDefaults/w:rPrDefault/w:rPr"/>
<xsl:variable name="base" select="//w:style[@w:type='paragraph' and @w:default='1'][1]/@w:styleId"/>
<xsl:template match="/">
<manuscript><styles>
<xsl:for-each select="//w:styles/w:style[@w:type='paragraph' and key('usage',@w:styleId)]">
<style id="{@w:styleId}" name="{w:name/@w:val}"><xsl:copy-of select="$defaults"/>
<xsl:call-template name="inherit"><xsl:with-param name="id" select="@w:styleId"/></xsl:call-template></style>
</xsl:for-each></styles>
<xsl:apply-templates select="//w:body//*[self::w:p or self::w:tbl][not(ancestor::w:tbl or ancestor::w:del or ancestor::w:drawing or ancestor::w:txbxContent or ancestor::mc:Choice[../mc:Fallback] or ancestor::mc:Choice[preceding-sibling::mc:Choice])]"/>
</manuscript>
</xsl:template>
<xsl:template match="w:tbl">
  <table>
    <xsl:choose>
      <xsl:when test=".//w:tbl or .//w:gridSpan[@w:val!=1] or .//w:vMerge or .//w:hMerge or .//w:gridBefore[@w:val!=0] or .//w:gridAfter[@w:val!=0] or .//w:tr[not(parent::w:tbl)] or .//w:tc[not(parent::w:tr)]">
        <xsl:attribute name="complex">1</xsl:attribute>
        <xsl:apply-templates select=".//w:p[not(ancestor::w:del or ancestor::w:drawing or ancestor::w:txbxContent or ancestor::mc:Choice[../mc:Fallback] or ancestor::mc:Choice[preceding-sibling::mc:Choice])]"/>
      </xsl:when>
      <xsl:otherwise>
        <xsl:for-each select="w:tblGrid/w:gridCol"><column width="{@w:w}"/></xsl:for-each>
        <xsl:for-each select="w:tr">
          <row><xsl:for-each select="w:tc">
            <cell><xsl:apply-templates select=".//w:p[not(ancestor::w:del or ancestor::w:drawing or ancestor::w:txbxContent or ancestor::mc:Choice[../mc:Fallback] or ancestor::mc:Choice[preceding-sibling::mc:Choice])]"/></cell>
          </xsl:for-each></row>
        </xsl:for-each>
      </xsl:otherwise>
    </xsl:choose>
  </table>
</xsl:template>
<xsl:template name="inherit">
<xsl:param name="id"/><xsl:param name="chain" select="'|'"/>
<xsl:if test="$id!='' and string-length($chain)&lt;2048 and not(contains($chain,concat('|',$id,'|')))">
<xsl:variable name="style" select="key('styles',$id)[1]"/>
<xsl:call-template name="inherit"><xsl:with-param name="id" select="$style/w:basedOn/@w:val"/><xsl:with-param name="chain" select="concat($chain,$id,'|')"/></xsl:call-template>
<xsl:copy-of select="$style/w:pPr|$style/w:rPr"/>
</xsl:if>
</xsl:template>
<xsl:template match="w:p"><p>
<format><xsl:copy-of select="$defaults"/>
<xsl:call-template name="inherit"><xsl:with-param name="id" select="$base"/></xsl:call-template>
<xsl:call-template name="inherit"><xsl:with-param name="id" select="w:pPr/w:pStyle/@w:val"/></xsl:call-template>
<xsl:copy-of select="w:pPr"/></format>
<xsl:apply-templates select=".//w:r[generate-id(ancestor::w:p[1])=generate-id(current()) and not(ancestor::w:del) and not(ancestor::mc:Choice[../mc:Fallback] | ancestor::mc:Choice[preceding-sibling::mc:Choice])]"/>
</p></xsl:template>
<xsl:template match="w:r"><run><format>
<xsl:call-template name="inherit"><xsl:with-param name="id" select="w:rPr/w:rStyle/@w:val"/></xsl:call-template>
<xsl:copy-of select="w:rPr"/></format>
<xsl:for-each select="w:t|w:tab|w:br|w:cr|w:noBreakHyphen|w:softHyphen|w:footnoteReference|w:drawing"><xsl:choose>
<xsl:when test="self::w:footnoteReference"><footnote id="{@w:id}"/></xsl:when>
<xsl:when test="self::w:drawing">
<xsl:choose>
<xsl:when test="(wp:inline|wp:anchor)/a:graphic/a:graphicData/pic:pic/pic:blipFill/a:blip[@r:embed]">
<xsl:for-each select="(wp:inline|wp:anchor)/a:graphic/a:graphicData/pic:pic/pic:blipFill/a:blip[@r:embed]">
<xsl:variable name="frame" select="ancestor::*[self::wp:inline or self::wp:anchor][1]"/>
<image id="{@r:embed}" cx="{$frame/wp:extent/@cx}" cy="{$frame/wp:extent/@cy}">
  <xsl:if test="$frame/self::wp:anchor">
    <float hfrom="{$frame/wp:positionH/@relativeFrom}" vfrom="{$frame/wp:positionV/@relativeFrom}"
      halign="{$frame/wp:positionH/wp:align}" valign="{$frame/wp:positionV/wp:align}"
      x="{$frame/wp:positionH/wp:posOffset}" y="{$frame/wp:positionV/wp:posOffset}"
      wrap="{local-name($frame/*[starts-with(local-name(),'wrap')][1])}"
      side="{$frame/*[starts-with(local-name(),'wrap')][1]/@wrapText}"
      behind="{$frame/@behindDoc}"/>
  </xsl:if>
</image>
</xsl:for-each>
</xsl:when>
<xsl:otherwise><image-unavailable/></xsl:otherwise>
</xsl:choose>
</xsl:when>
<xsl:when test="self::w:tab"><tab/></xsl:when><xsl:when test="self::w:br[@w:type='page']"><page-break/></xsl:when>
<xsl:when test="self::w:br or self::w:cr"><br/></xsl:when>
<xsl:when test="self::w:noBreakHyphen"><t>‑</t></xsl:when><xsl:when test="self::w:softHyphen"><t>­</t></xsl:when>
<xsl:otherwise><t><xsl:value-of select="."/></t></xsl:otherwise></xsl:choose></xsl:for-each></run></xsl:template>
</xsl:stylesheet>
