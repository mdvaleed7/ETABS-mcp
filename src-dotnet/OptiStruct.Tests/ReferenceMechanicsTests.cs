using OptiStruct.Core.Results;
using OptiStruct.Engineering.Numerical;
using static OptiStruct.Engineering.Numerical.ReferenceMechanics;
using Xunit;

namespace OptiStruct.Tests;

public class ReferenceMechanicsTests
{
    [Fact]
    public void BeamReactionAndDeflectionFixtures()
    {
        // Algebraic support reactions about the global origin, not internal sagging moments.
        Assert.Equal((10d,-40d),Cantilever(10,4));
        Assert.Equal((30d,45d),SimpleUdl(10,6));
        Assert.Equal((22.5d,75d,-45d),TwoSpan(10,6));
        var d=StructuralMath.CantileverTipDeflectionMm(10,4,200000,0.3,80000000,5000);
        Assert.Equal(13.3333333333333,d.BendingMm,9);
        Assert.Equal(0.1248,d.ShearMm,8);
    }
    [Fact]
    public void ElasticMemberAndPeriodFixtures()
    {
        Assert.Equal(0.5,AxialMovementMm(100,5,200000,5000),10);
        Assert.Equal(-0.4,AxialMovementMm(-300,3,25000,90000),10);
        Assert.Equal(0.628318530717959,PeriodSeconds(10,1000),10);
        Assert.Equal(1.53125,DynamicPressureKpa(1.225,50),10);
        // Two identical bonded 100 by 100 layers equal one 100 by 200 solid.
        Assert.Equal(13333.3333333333,CompositeEiKnm2(200000,1e8/12,10000,200000,1e8/12,10000,100),7);
        Assert.Equal(9869.60440108936,StructuralMath.EulerBucklingLoadKn(200000,80000000,4000),8);
    }
    [Fact]
    public void SoilContactAndShearFixtures()
    {
        Assert.Equal((100d,100d,100d,true),RigidBase(800,2,4));
        Assert.Equal((100d,50d,150d,true),RigidBase(1200,3,4,0.25));
        var q=RigidBase(1800,3,6,-0.15,0.2);
        Assert.Equal(50,q.MinKpa,10);
        Assert.Equal(150,q.MaxKpa,10);
        Assert.False(RigidBase(800,2,4,0.4).FullContact);
        Assert.Equal(.00025,SettlementM(5,20000),10);
        Assert.Equal(.5,AverageShearMpa(100,1000,200),10);
        Assert.Equal(.25,AverageShearMpa(120,2400,200),10);
        Assert.Throws<ArgumentOutOfRangeException>(()=>RigidBase(100,0,2));
        Assert.Throws<ArgumentOutOfRangeException>(()=>PeriodSeconds(double.NaN,3));
        Assert.Throws<ArgumentOutOfRangeException>(()=>DynamicPressureKpa(1.2,-1));
    }
    [Theory]
    [InlineData("QA_UNIT","kN",10d,true,"MATCH")]
    [InlineData("QA_UNIT","kN",-10d,true,"MISMATCH")]
    [InlineData("QA_UNIT","N",10d,true,"NOT_CHECKED")]
    [InlineData("DEAD","kN",10d,true,"NOT_CHECKED")]
    [InlineData("QA_UNIT","kN",double.NaN,true,"NOT_CHECKED")]
    [InlineData("QA_UNIT","kN",null,true,"NOT_CHECKED")]
    [InlineData("QA_UNIT","kN",10d,false,"NOT_CHECKED")]
    public void EvidenceIsScoped(string load,string unit,double? value,bool current,string expected)
    {
        Assert.Equal(expected,new BenchmarkReading(load,unit,value,current).Compare("QA_UNIT","kN",10,0.001));
    }
}
