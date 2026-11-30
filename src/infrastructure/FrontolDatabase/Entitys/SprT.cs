using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FrontolDatabase.Entitys;

[Table("SPRT")]
public class SprT
{
    [Key]
    [Column("ID")]
    public int Id { get; set; }

    [Column("CODE")]
    public int Code { get; set; }

    [Column("MARK")]
    public string Mark { get; set; } = string.Empty;

    [Column("NAME")]
    public string Name { get; set; } = string.Empty;

    [Column("ISWARE")]
    public int IsWare { get; set; }

    // Поля ниже Frontol заполняет не всегда: в базе они nullable, поэтому и здесь
    // только nullable-типы — иначе чтение падает на DBNull (см. сбор продаж).
    [Column("PARENTID")]
    public int? ParentId { get; set; }

    [Column("HIERLEVEL")]
    public int? HierLevel { get; set; }

    [Column("FLAGS")]
    public int? Flags { get; set; }

    [Column("TAXGROUPID")]
    public int? TaxGroupId { get; set; }

    [Column("MEASURE")]
    public int? Measure { get; set; }

    [Column("ITEMTYPE")]
    public int? ItemType { get; set; }

    [Column("PRINTGROUPCLOSE")]
    public int? PrintGroupClose { get; set; }

    [Column("DELETED")]
    public int Deleted { get; set; }

    [Column("WARETYPE")]
    public int WareType { get; set; }

    // Домен Frontol: REWARDVAL NOT NULL и без DEFAULT. Пропуск колонки в INSERT даёт NULL
    // и validation error. Чтение тоже не nullable: пустого значения в базе не бывает.
    [Column("REWARDVAL")]
    public double RewardVal { get; set; }
}
