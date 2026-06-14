namespace TTRPGMaker.Domain;

/// <summary>
/// The four data types an attribute can hold. This is shared between
/// the database entities (Attributes, AttributeInstances) and the
/// formula engine, since a formula's result must match the type of
/// the attribute it belongs to.
/// </summary>
public enum AttributeType
{
    Number,
    String,
    Boolean,

    /// <summary>
    /// A string value that must be one of a predefined set of options
    /// (stored separately in EnumOptions / EnumInstanceOptions).
    /// </summary>
    Enum
}
